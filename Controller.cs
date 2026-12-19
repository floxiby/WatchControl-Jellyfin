using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Text.Json;

namespace Jellyfin.Plugin.WatchControl;
[ApiController,Authorize,Route("WatchControl")]
public sealed class Controller(IUserManager users,MediaService media,StateStore store,CleanupService cleanup):ControllerBase
{
    private Config Config=>Plugin.Instance?.Configuration??new();
    private User Current()
    {
        if(string.Equals(User.FindFirstValue("Jellyfin-IsApiKey"),"true",StringComparison.OrdinalIgnoreCase)||!Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"),out var id)||id==Guid.Empty||users.GetUserById(id) is not User u||u.HasPermission(PermissionKind.IsDisabled))throw new ApiException("Session utilisateur Jellyfin nécessaire.",401);
        return u;
    }
    private void Admin(){if(!Current().HasPermission(PermissionKind.IsAdministrator))throw new ApiException("Réservé aux administrateurs.",403);}
    private IActionResult JsonOk(object d)=>new JsonResult(d,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private IActionResult Safe(Func<IActionResult> action)
    {
        Response.Headers.CacheControl="private, no-store";
        try{return action();}catch(ApiException e){return StatusCode(e.Status,new{error=e.Message});}
        catch(InvalidOperationException){return StatusCode(503,new{error="État Watch Control indisponible. Consultez les journaux du serveur."});}
        catch(IOException){return StatusCode(503,new{error="Écriture des préférences impossible."});}
    }
    private object[] List(User target,bool globalOnly=false)=>store.Read(target.Id).Where(e=>!globalOnly||e.Scope==Scopes.Global).Select(e=>{
        var item=media.Visible(e.ItemId,target);return (object)new{e.ItemId,e.Scope,e.Created,media=item==null?null:media.Describe(item,target)};
    }).ToArray();
    [HttpGet("page")] public IActionResult Page()=>Safe(()=>{Current();return File(typeof(Plugin).Assembly.GetManifestResourceStream("WatchControl.page.html")!,"text/html; charset=utf-8");});
    [HttpGet("status")]public IActionResult Status()=>Safe(()=>{Current();return JsonOk(Config);});
    [HttpGet("items")]public IActionResult Items()=>Safe(()=>JsonOk(new{items=List(Current(),true)}));
    // Explicit, account-scoped machine-readable API. No home-only exclusions in this contract.
    private object Hidden(User target)
    {
        var ids=Config.HideEnabled?store.HiddenFor([target.Id]):[];
        return new{userId=target.Id,itemIds=ids,effectiveItemIds=media.Expand(target,ids.ToHashSet())};
    }
    [HttpGet("hidden")]public IActionResult HiddenItems()=>Safe(()=>JsonOk(Hidden(Current())));
    [HttpGet("admin/hidden/{id:guid}")]public IActionResult AdminHidden(Guid id)=>Safe(()=>{Admin();return JsonOk(Hidden(users.GetUserById(id)??throw new ApiException("Utilisateur introuvable.",404)));});
    // Persisted home-only removals used by Jellyfin Web, including custom home sections.
    [HttpGet("home-filter")]public IActionResult HomeFilter()=>Safe(()=>{
        var u=Current();var entries=store.Read(u.Id);
        var resume=Rules.ScopeIds(entries,Config,Scopes.Resume,true);
        var nextUp=Rules.ScopeIds(entries,Config,Scopes.NextUp,true);
        return JsonOk(new{resumeIds=media.Expand(u,resume),nextUpIds=media.Expand(u,nextUp)});
    });
    [HttpGet("item/{id:guid}")]public IActionResult Item(Guid id)=>Safe(()=>{var u=Current();return JsonOk(media.Detail(media.Visible(id,u)??throw new ApiException("Média inaccessible.",404),u,store.Read(u.Id)));});
    public sealed record Change(Guid ItemId,string Scope,bool Hide);
    [HttpPost("change"),RequestSizeLimit(4096)]public IActionResult ChangeMy([FromBody]Change input)=>Safe(()=>ChangeFor(Current(),input,false));
    private IActionResult ChangeFor(User target,Change input,bool admin)
    {
        if(!Scopes.Valid(input.Scope)||input.ItemId==Guid.Empty)throw new ApiException("Référence invalide.",400);
        if(input.Hide&&!Scopes.Enabled(Config,input.Scope))throw new ApiException("Fonctionnalité désactivée.",403);
        if(!input.Hide&&(admin||store.Read(target.Id).Any(e=>e.ItemId==input.ItemId&&e.Scope==input.Scope)))
            return JsonOk(new{changed=store.Set(target.Id,input.ItemId,input.Scope,false),id=input.ItemId,scope=input.Scope});
        var item=media.Visible(input.ItemId,target)??throw new ApiException("Média inaccessible.",404);
        Guid id=MediaService.ScopeTarget(item,input.Scope);
        if(input.Hide&&id!=item.Id&&media.Visible(id,target)==null)throw new ApiException("Série inaccessible.",404);
        return JsonOk(new{changed=store.Set(target.Id,id,input.Scope,input.Hide),id,scope=input.Scope});
    }
    [HttpGet("admin")]public IActionResult Dashboard()=>Safe(()=>{Admin();return JsonOk(new{config=Config,stats=store.Stats(),users=users.GetUsers().Select(u=>new{id=u.Id,name=u.Username,disabled=u.HasPermission(PermissionKind.IsDisabled)})});});
    [HttpGet("admin/user/{id:guid}")]public IActionResult UserItems(Guid id)=>Safe(()=>{Admin();return JsonOk(new{items=List(users.GetUserById(id)??throw new ApiException("Utilisateur introuvable.",404))});});
    [HttpGet("admin/user/{id:guid}/search")]public IActionResult AdminSearch(Guid id,[FromQuery]string term)=>Safe(()=>{Admin();return JsonOk(media.Search(users.GetUserById(id)??throw new ApiException("Utilisateur introuvable.",404),term));});
    [HttpPost("admin/user/{id:guid}/change"),RequestSizeLimit(4096)]public IActionResult AdminChange(Guid id,[FromBody]Change input)=>Safe(()=>{Admin();return ChangeFor(users.GetUserById(id)??throw new ApiException("Utilisateur introuvable.",404),input,true);});
    [HttpPost("admin/config"),RequestSizeLimit(4096)]public IActionResult SaveConfig([FromBody]Config c)=>Safe(()=>{Admin();if(c.ResumeExpiryDays<1||c.ResumeExpiryDays>36500)throw new ApiException("Délai invalide.",400);(Plugin.Instance??throw new InvalidOperationException()).UpdateConfiguration(c);return JsonOk(new{ok=true});});
    [HttpPost("admin/cleanup")]public IActionResult Cleanup()=>Safe(()=>{Admin();return JsonOk(new{removed=cleanup.Run(HttpContext.RequestAborted)});});
    [HttpPost("admin/reset/{category}")]public IActionResult Reset(string category)=>Safe(()=>{Admin();if(category!="stats"&&!Scopes.Valid(category))throw new ApiException("Catégorie invalide.",400);return JsonOk(new{removed=store.Reset(category)});});
    private sealed class ApiException(string message,int status):Exception(message){public int Status=>status;}
}
