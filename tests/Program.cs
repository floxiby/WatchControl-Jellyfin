using Jellyfin.Plugin.WatchControl;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using System.Reflection;
using System.Security.Claims;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ControlApiController=Jellyfin.Plugin.WatchControl.Controller;

var path=Path.Combine(Path.GetTempPath(),"wc-tests-"+Guid.NewGuid(),"state.json");
var a=Guid.NewGuid();var b=Guid.NewGuid();var film=Guid.NewGuid();var series=Guid.NewGuid();var episode=Guid.NewGuid();var season=Guid.NewGuid();
int pass=0;
void Check(bool ok,string label){if(!ok)throw new Exception("ÉCHEC: "+label);Console.WriteLine("OK "+label);pass++;}
try
{
    var store=new StateStore(path,NullLogger.Instance);
    Check(store.Read(a).Length==0,"état initial vide");
    Check(store.Set(a,film,Scopes.Global,true),"masquage enregistré");
    Check(!store.Set(a,film,Scopes.Global,true),"masquage idempotent");
    Check(store.Read(b).Length==0,"isolation des comptes");
    store.Set(a,series,Scopes.Resume,true);store.Set(a,series,Scopes.NextUp,true);store.Set(a,series,Scopes.Global,true);
    Check(store.Read(a).Length==4,"catégories indépendantes");
    Check(store.HiddenFor([a,b]).ToHashSet().SetEquals([film,series]),"contrat Watch Finder: uniquement masquages globaux");
    Check(store.Playback(a,episode,series)==2,"lecture d’un épisode: restauration des deux retraits de série");
    Check(store.Read(a).Any(e=>e.ItemId==series&&e.Scope==Scopes.Global),"lecture conserve le masquage global");
    Check(store.Playback(b,episode,series)==0,"lecture d’un autre compte sans effet");
    store.Set(b,film,Scopes.Resume,true);
    Check(store.Playback(b,film,null)==1&&store.Read(b).Length==0,"lecture d’un film restaure son retrait");
    var aUser=new User("A","auth","reset"){Id=a};
    var bUser=new User("B","auth","reset"){Id=b};
    aUser.SetPermission(PermissionKind.IsAdministrator,false);
    bUser.SetPermission(PermissionKind.IsAdministrator,true);
    var userManager=Stub.Create<IUserManager>((m,args)=>m.Name=="GetUserById"&&args?[0] is Guid uid?uid==a?aUser:uid==b?bUser:null:null);
    var library=Stub.Create<ILibraryManager>((m,args)=>m.Name=="GetItemById"&&args?[0] is Guid mid&&mid==series?new Series{Id=series}:m.Name=="GetItemIds"?new List<Guid>{episode,season}:null);
    var service=new MediaService(library,Stub.Create<IUserDataManager>((m,args)=>null));
    ControlApiController Api(Guid account,bool key=false)
    {
        var ctx=new DefaultHttpContext(){User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("Jellyfin-UserId",account.ToString()),new Claim("Jellyfin-IsApiKey",key?"true":"false")},"test"))};
        return new ControlApiController(userManager,service,store,new CleanupService(store,userManager,service,NullLogger<CleanupService>.Instance)){ControllerContext=new ControllerContext{HttpContext=ctx}};
    }
    JsonElement Json(IActionResult r)=>JsonSerializer.SerializeToElement(((JsonResult)r).Value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    Guid[] Ids(JsonElement e,string key)=>e.GetProperty(key).EnumerateArray().Select(i=>i.GetGuid()).ToArray();
    // Home-only scope must never appear in the global API, including after reload.
    store.Set(a,episode,Scopes.Resume,true);
    Check(Ids(Json(Api(a).HiddenItems()),"itemIds").ToHashSet().SetEquals([film,series]),"API personnelle : uniquement les masquages globaux");
    Check(Ids(Json(Api(a).HiddenItems()),"effectiveItemIds").ToHashSet().SetEquals([film,series,episode,season]),"API : propagation aux épisodes et saisons");
    Check(Ids(Json(Api(b).HiddenItems()),"itemIds").Length==0,"API : isolation entre comptes");
    store.Set(b,film,Scopes.Resume,true);
    Check(Json(Api(b).Items()).GetProperty("items").GetArrayLength()==0,"page personnelle : retraits d’accueil exclus côté serveur");
    Check(Ids(Json(Api(b).HomeFilter()),"resumeIds").Contains(film),"accueil : retrait individuel conservé");
    Check(Ids(Json(Api(b).HomeFilter()),"nextUpIds").Length==0,"accueil : retrait d’une ligne indépendant de l’autre");
    store.Set(b,film,Scopes.Resume,false);
    Check(Api(a).AdminHidden(b) is ObjectResult denied&&denied.StatusCode==403,"API : autre utilisateur réservé à l’administrateur");
    Check(Ids(Json(Api(b).AdminHidden(a)),"itemIds").ToHashSet().SetEquals([film,series]),"API : consultation administrateur autorisée");
    Check(Api(a,true).HiddenItems() is ObjectResult keyDenied&&keyDenied.StatusCode==401,"API : rejet des clés API sans compte");
    var home=Json(Api(a).HomeFilter());
    Check(Ids(home,"resumeIds").Contains(episode),"API accueil : retrait effectif d’un épisode");
    Check(Rules.ScopeIds(store.Read(a),new Config(),Scopes.Resume).SetEquals([episode]),"retrait distinct du masquage global");
    Check(!Rules.ScopeIds(store.Read(a),new Config{ResumeEnabled=false},Scopes.Resume).Any(),"retrait désactivé : liste vide");
    Check(Rules.RequestScope("/UserItems/Resume/","") == Scopes.Resume&&Rules.RequestScope("/Items","GetResumeItemsLegacy")==Scopes.Resume,"routes de reprise normalisées");
    Check(Rules.RequestScope("/Shows/NextUp","")==Scopes.NextUp&&Rules.RequestScope("/Items","GetItems")==Scopes.Global,"scope limité aux endpoints dédiés");
    typeof(WatchControlApi).GetProperty("Store",BindingFlags.Static|BindingFlags.NonPublic)!.SetValue(null,store);
    Check(WatchControlApi.GetHiddenItemIds(a).ToHashSet().SetEquals([film,series])&&MovieNightBridge.GetHiddenItemIds([a]).ToHashSet().SetEquals([film,series]),"contrat public et compatibilité Watch Finder");
    store.Set(a,episode,Scopes.Resume,false);
    var reloaded=new StateStore(path,NullLogger.Instance);
    Check(reloaded.Read(a).Length==2,"persistance après redémarrage");
    Check(reloaded.Set(a,film,Scopes.Global,false),"restauration manuelle");
    Check(reloaded.Read(a).Single().ItemId==series,"restauration limitée au média");
    reloaded.Set(a,film,Scopes.Resume,true);reloaded.Set(b,film,Scopes.Global,true);
    Check(reloaded.Reset(Scopes.Resume)==1&&reloaded.Read(a).Length==1&&reloaded.Read(b).Length==1,"réinitialisation par catégorie");
    Check(reloaded.Cleanup(id=>id==a,id=>id!=series)==2&&reloaded.Read(a).Length==0&&reloaded.Read(b).Length==0,"nettoyage médias et comptes supprimés");
    reloaded.Set(a,film,Scopes.Global,true);reloaded.Set(a,film,Scopes.Resume,true);reloaded.Set(b,film,Scopes.Global,true);
    int lookups=0;
    Check(reloaded.Cleanup(_=>true,_=>{lookups++;return true;})==0&&lookups==1,"nettoyage déduplique les recherches média");
    var before=File.ReadAllText(path);
    Check(reloaded.Cleanup(_=>true,_=>true)==0&&File.ReadAllText(path)==before,"nettoyage sans références obsolètes ne modifie pas le fichier");
    bool failed=false;try{reloaded.Cleanup(_=>true,_=>throw new IOException());}catch(IOException){failed=true;}
    Check(failed&&File.ReadAllText(path)==before,"échec de consultation ne supprime aucune référence");
    using(var cts=new CancellationTokenSource())
    {
        bool cancelled=false;try{reloaded.Cleanup(_=>true,_=>{cts.Cancel();return false;},cts.Token);}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&File.ReadAllText(path)==before,"annulation du nettoyage sans modification");
    }
    Check(reloaded.Cleanup(_=>true,id=>{reloaded.Set(a,id,Scopes.Global,false);reloaded.Set(a,id,Scopes.Global,true);return false;})==2&&reloaded.Read(a).Single().Scope==Scopes.Global,"nettoyage préserve une référence recréée pendant la consultation");
    Check(reloaded.Cleanup(_=>false,_=>throw new Exception("inattendu"))==1,"compte supprimé sans recherche des médias");
    reloaded.Set(a,series,Scopes.Global,true);reloaded.Set(a,film,Scopes.Resume,true);reloaded.Set(Guid.NewGuid(),series,Scopes.NextUp,true);
    aUser.SetPermission(PermissionKind.IsDisabled,true);
    var cleanup=new CleanupService(reloaded,userManager,service,NullLogger<CleanupService>.Instance);
    var task=new CleanupTask(cleanup);
    Check(task.GetDefaultTriggers().Single().Type==TaskTriggerInfoType.DailyTrigger&&task.GetDefaultTriggers().Single().TimeOfDayTicks==TimeSpan.FromHours(4).Ticks,"tâche quotidienne native à 04 h");
    task.ExecuteAsync(new Progress<double>(),CancellationToken.None).GetAwaiter().GetResult();
    Check(reloaded.Read(a).Single().ItemId==series,"tâche automatique conserve le média existant et le compte désactivé");
    reloaded.Reset(Scopes.Global);aUser.SetPermission(PermissionKind.IsDisabled,false);
    Parallel.For(0,20,_=>reloaded.Set(a,Guid.NewGuid(),Scopes.Global,true));
    Check(reloaded.Read(a).Length==20,"écritures concurrentes sérialisées");
    reloaded.Reset("stats");
    Check(JsonSerializer.Serialize(reloaded.Stats()).Contains("\"actions\":{}"),"réinitialisation des statistiques");
    Check(reloaded.Read(a).Length==20,"statistiques réinitialisées sans restaurer les contenus");
    Check(Rules.Excluded([series],episode,series,season,null),"filtrage de l’épisode d’une série masquée");
    Check(Rules.Excluded([season],episode,series,season,null),"filtrage de l’épisode d’une saison masquée");
    Check(!Rules.Excluded([film],episode,series,season,null),"média indépendant inchangé");
    Check(!Scopes.Enabled(new Config{HideEnabled=false},Scopes.Global),"désactivation du masquage");
    Check(new Config().ResumeExpiryDays==365,"délai de reprise configurable");
    var now=DateTimeOffset.UtcNow;
    Check(Rules.Expired(now.AddDays(-366),now,365),"reprise abandonnée au-delà du délai");
    Check(!Rules.Expired(now.AddDays(-365),now,365)&&!Rules.Expired(null,now,365),"limite exacte et absence de date préservées");
    Check(!Rules.Expired(now.AddDays(-366),now,0),"délai désactivé sans effet");
    File.WriteAllText(path,"corruption volontaire");
    var broken=new StateStore(path,NullLogger.Instance);bool rejected=false;
    try{broken.Set(a,film,Scopes.Global,true);}catch(InvalidOperationException){rejected=true;}
    Check(rejected&&File.ReadAllText(path)=="corruption volontaire","fichier illisible protégé contre écrasement");
    Console.WriteLine($"{pass} tests réussis.");
}
finally{if(Directory.Exists(Path.GetDirectoryName(path)))Directory.Delete(Path.GetDirectoryName(path)!,true);}

public class Stub:DispatchProxy
{
    private Func<MethodInfo,object?[]?,object?>? handler;
    public static T Create<T>(Func<MethodInfo,object?[]?,object?> handler) where T:class
    {
        var proxy=DispatchProxy.Create<T,Stub>();
        ((Stub)(object)proxy).handler=handler;return proxy;
    }
    protected override object? Invoke(MethodInfo? m,object?[]? args)=>handler!(m!,args);
}
