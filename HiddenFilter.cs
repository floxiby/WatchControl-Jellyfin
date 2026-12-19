using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using MediaBrowser.Model.Search;
using Jellyfin.Data.Enums;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Logging;
using System.Security.Claims;

namespace Jellyfin.Plugin.WatchControl;
// Filter only authenticated, user-scoped browsing responses. A direct item GET / playback is untouched.
public sealed class HiddenFilter(StateStore store,MediaService media,IUserManager users,IUserDataManager data,ILogger<HiddenFilter> log):IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context,ActionExecutionDelegate next)
    {
        var http=context.HttpContext;
        var cfg=Plugin.Instance?.Configuration;
        if(cfg==null||!Microsoft.AspNetCore.Http.HttpMethods.IsGet(http.Request.Method)||context.ActionDescriptor is not ControllerActionDescriptor action||action.ControllerTypeInfo.Assembly.GetName().Name!="Jellyfin.Api"||
            !Guid.TryParse(http.User.FindFirstValue("Jellyfin-UserId"),out var caller)||caller==Guid.Empty||string.Equals(http.User.FindFirstValue("Jellyfin-IsApiKey"),"true",StringComparison.OrdinalIgnoreCase))
        {await next();return;}
        if(context.ActionArguments.TryGetValue("userId",out var arg)&&arg is Guid target&&target!=Guid.Empty&&target!=caller){await next();return;}
        var user=users.GetUserById(caller);if(user==null||user.HasPermission(PermissionKind.IsDisabled)){await next();return;}
        var scope=Rules.RequestScope(http.Request.Path.Value,action.ActionName);
        Entry[] entries;
        try{entries=store.Read(caller);}catch(Exception ex){log.LogError(ex,"Watch Control: filtrage ignoré, état indisponible");await next();return;}
        var ids=Rules.ScopeIds(entries,cfg,scope,true);
        bool expiry=scope==Scopes.Resume&&cfg.ResumeEnabled&&cfg.ResumeExpiryEnabled&&cfg.ResumeExpiryDays>0;
        if(ids.Count==0&&!expiry){await next();return;}
        // Generic Items API accepts excludeItemIds; apply exact IDs before paging if supported.
        if(context.ActionArguments.ContainsKey("excludeItemIds")&&action.Parameters.Any(p=>p.Name=="excludeItemIds"&&p.ParameterType==typeof(Guid[])))
        {
            var existing=context.ActionArguments["excludeItemIds"] as Guid[]??[];
            try{context.ActionArguments["excludeItemIds"]=existing.Concat(media.Expand(user,ids)).Distinct().ToArray();}
            catch(Exception ex){log.LogWarning(ex,"Watch Control: propagation avant pagination indisponible.");context.ActionArguments["excludeItemIds"]=existing.Concat(ids).Distinct().ToArray();}
        }
        // Home rows usually request a short first page. Fetch a modest buffer to replace removed entries,
        // without changing native cutoff or the semantics of paged library screens.
        int? rowLimit=null;
        if(scope!=Scopes.Global&&context.ActionArguments.TryGetValue("limit",out var lim)&&lim is int requested&&requested>0&&requested<=100&&
            (!context.ActionArguments.TryGetValue("startIndex",out var start)||start is not int si||si==0))
        {
            rowLimit=requested;
            context.ActionArguments["limit"]=Math.Min(200,requested+Math.Min(100,ids.Count+(expiry?20:0)));
        }
        var result=await next();
        if(result.Exception!=null)return;
        // API actions can return ObjectResult or JsonResult. Both must honor the saved exclusions.
        var obj=result.Result as ObjectResult;
        var json=result.Result as JsonResult;
        if((obj==null&&json==null)||obj?.StatusCode is >=400||json?.StatusCode is >=400)return;
        var value=obj!=null?obj.Value:json!.Value;
        void SetValue(object replacement){if(obj!=null)obj.Value=replacement;else json!.Value=replacement;}
        try
        {
            bool Keep(BaseItemDto dto)
            {
                if(Rules.Excluded(ids,dto.Id,dto.SeriesId,dto.SeasonId,dto.ParentId))return false;
                if(ids.Count>0&&dto.Type is BaseItemKind.Episode or BaseItemKind.Season&&(dto.SeriesId is null || dto.SeriesId==Guid.Empty) && media.Find(dto.Id) is {} child&&MediaService.SeriesId(child) is Guid sid&&ids.Contains(sid))return false;
                if(expiry)
                {
                    var date=dto.UserData?.LastPlayedDate;
                    if(date==null&&media.Find(dto.Id) is {} item)date=data.GetUserData(user,item)?.LastPlayedDate;
                    if(Rules.Expired(date,DateTimeOffset.UtcNow,cfg.ResumeExpiryDays))return false;
                }
                return true;
            }
            if(value is QueryResult<BaseItemDto> q)
            {
                var old=q.Items.Count;var filtered=q.Items.Where(Keep).ToArray();
                q.TotalRecordCount=Math.Max(filtered.Length,q.TotalRecordCount-(old-filtered.Length));
                q.Items=rowLimit.HasValue?filtered.Take(rowLimit.Value).ToArray():filtered;
            }
            else if(value is IEnumerable<BaseItemDto> list)SetValue(list.Where(Keep).Take(rowLimit??int.MaxValue).ToArray());
            else if(value is IEnumerable<RecommendationDto> recommendations)
            {
                SetValue(recommendations.Where(r=>!ids.Contains(r.CategoryId)).Select(r=>new RecommendationDto{BaselineItemName=r.BaselineItemName,CategoryId=r.CategoryId,RecommendationType=r.RecommendationType,Items=r.Items.Where(Keep).ToArray()}).Where(r=>r.Items.Count>0).ToArray());
            }
            else if(value is SearchHintResult hints)
            {
                var kept=hints.SearchHints.Where(h=>!ids.Contains(h.Id)&&!(media.Find(h.Id) is {} item&&MediaService.SeriesId(item) is Guid series&&ids.Contains(series))).ToArray();
                SetValue(new SearchHintResult(kept,Math.Max(kept.Length,hints.TotalRecordCount-(hints.SearchHints.Count-kept.Length))));
            }
            http.Response.Headers.CacheControl="private, no-store";
        }
        catch(Exception ex){log.LogError(ex,"Watch Control: erreur du filtrage de réponse.");}
    }
}
public static class Rules
{
    public static HashSet<Guid> ScopeIds(IEnumerable<Entry> entries,Config config,string scope,bool includeGlobal=false)=>
        entries.Where(e=>Scopes.Enabled(config,e.Scope)&&(e.Scope==scope||(includeGlobal&&e.Scope==Scopes.Global))).Select(e=>e.ItemId).ToHashSet();
    public static string RequestScope(string? path,string? action)
    {
        var p=(path??"").TrimEnd('/');
        if(p.EndsWith("/Resume",StringComparison.OrdinalIgnoreCase)||string.Equals(action,"GetResumeItems",StringComparison.OrdinalIgnoreCase)||string.Equals(action,"GetResumeItemsLegacy",StringComparison.OrdinalIgnoreCase))return Scopes.Resume;
        if(p.EndsWith("/NextUp",StringComparison.OrdinalIgnoreCase)||string.Equals(action,"GetNextUp",StringComparison.OrdinalIgnoreCase))return Scopes.NextUp;
        return Scopes.Global;
    }
    public static bool Expired(DateTimeOffset? last,DateTimeOffset now,int days)=>last.HasValue&&days>0&&last.Value<now.AddDays(-Math.Clamp(days,1,36500));
    public static bool Excluded(HashSet<Guid> ids,Guid item,Guid? series,Guid? season,Guid? parent)=>ids.Contains(item)||(series.HasValue&&ids.Contains(series.Value))||(season.HasValue&&ids.Contains(season.Value))||(parent.HasValue&&ids.Contains(parent.Value));
}
