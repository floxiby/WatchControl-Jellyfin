using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.WatchControl;
public sealed class MediaService(ILibraryManager library,IUserDataManager data)
{
    public BaseItem? Visible(Guid id,User user)
    {
        var item=library.GetItemById(id);
        return item!=null && item.IsVisibleStandalone(user)?item:null;
    }
    public BaseItem? Find(Guid id)=>library.GetItemById(id);
    private sealed record Exclusions(Guid[] Items,DateTimeOffset Expires);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid User,string SourceKey),Exclusions> exclusionCache=new();
    public Guid[] Expand(User user,HashSet<Guid> source)
    {
        if(source.Count==0)return [];
        var key=(user.Id,string.Join(",",source.OrderBy(id=>id)));
        var now=DateTimeOffset.UtcNow;
        if(exclusionCache.TryGetValue(key,out var cache)&&cache.Expires>now)return cache.Items;
        foreach(var expired in exclusionCache.Where(x=>x.Value.Expires<=now).Select(x=>x.Key))exclusionCache.TryRemove(expired,out _);
        var ids=source.ToHashSet();
        var ancestors=source.Where(id=>library.GetItemById(id) is Series or Season).ToArray();
        if(ancestors.Length>0)
            ids.UnionWith(library.GetItemIds(new InternalItemsQuery(user){AncestorIds=ancestors,Recursive=true,IncludeItemTypes=[BaseItemKind.Season,BaseItemKind.Episode],IsVirtualItem=false,EnableTotalRecordCount=false}));
        var result=ids.ToArray();
        exclusionCache[key]=new(result,now.AddSeconds(60));
        return result;
    }
    public static Guid? SeriesId(BaseItem item)=>item switch{Episode e=>e.SeriesId,Season s=>s.SeriesId,Series s=>s.Id,_=>null};
    public static Guid ScopeTarget(BaseItem item,string scope)=>scope==Scopes.Global?item.Id:SeriesId(item) is Guid id&&id!=Guid.Empty?id:item.Id;
    public object Describe(BaseItem item,User u)
    {
        var d=data.GetUserData(u,item);
        return new{id=item.Id,name=item.Name,type=item.GetBaseItemKind().ToString(),year=item.ProductionYear,seriesId=SeriesId(item),positionTicks=d?.PlaybackPositionTicks??0,runTimeTicks=item.RunTimeTicks,played=d?.Played??false,lastPlayed=d?.LastPlayedDate,playCount=d?.PlayCount??0};
    }
    public object[] Search(User u,string term)
    {
        if(string.IsNullOrWhiteSpace(term)||term.Length>150)return [];
        return library.GetItemsResult(new InternalItemsQuery(u){SearchTerm=term,Recursive=true,IsVirtualItem=false,Limit=25,EnableTotalRecordCount=false}).Items
            .Where(item=>item.IsVisibleStandalone(u)).Select(item=>Describe(item,u)).ToArray();
    }
    public object Detail(BaseItem item,User u,Entry[] entries)
    {
        int? total=null,seen=null;
        if(item is Series && Plugin.Instance?.Configuration.SeriesProgressEnabled!=false)
        {
            var episodes=library.GetItemsResult(new InternalItemsQuery(u){AncestorIds=[item.Id],Recursive=true,IncludeItemTypes=[BaseItemKind.Episode],IsVirtualItem=false,EnableTotalRecordCount=false}).Items;
            var accessible=episodes.Where(e=>e.IsVisible(u,false)).ToArray();total=accessible.Length;seen=0;
            foreach(var chunk in accessible.Chunk(400))
            {
                var batch=data.GetUserDataBatch(chunk,u);
                seen+=chunk.Count(e=>batch.GetValueOrDefault(e.Id)?.Played==true);
            }
        }
        Guid target=ScopeTarget(item,Scopes.Resume);
        var ancestor=entries.FirstOrDefault(e=>e.Scope==Scopes.Global&&e.ItemId!=item.Id&&(e.ItemId==target||(item is Episode episode&&episode.SeasonId==e.ItemId)));
        return new{media=Describe(item,u),totalEpisodes=total,watchedEpisodes=seen,global=entries.Any(e=>e.ItemId==item.Id&&e.Scope==Scopes.Global),inheritedGlobal=ancestor!=null,inheritedGlobalId=ancestor?.ItemId,resume=entries.Any(e=>e.ItemId==target&&e.Scope==Scopes.Resume),nextUp=entries.Any(e=>e.ItemId==target&&e.Scope==Scopes.NextUp)};
    }
}
public sealed class PlaybackObserver(ISessionManager sessions,StateStore state,ILogger<PlaybackObserver> log):IHostedService
{
    public Task StartAsync(CancellationToken ct){WatchControlApi.Store=state;sessions.PlaybackStart+=OnPlayback;return Task.CompletedTask;}
    public Task StopAsync(CancellationToken ct){sessions.PlaybackStart-=OnPlayback;WatchControlApi.Store=null;return Task.CompletedTask;}
    private void OnPlayback(object? sender,PlaybackProgressEventArgs e)
    {
        try
        {
            if(e.Item==null)return;
            foreach(var u in e.Users)state.Playback(u.Id,e.Item.Id,MediaService.SeriesId(e.Item));
        }
        catch(Exception ex){log.LogError(ex,"Watch Control: réapparition après lecture impossible.");}
    }
}
