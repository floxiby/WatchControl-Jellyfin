using MediaBrowser.Controller;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Jellyfin.Plugin.WatchControl;

public static class Scopes
{
    public const string Global="global", Resume="resume", NextUp="nextUp";
    public static bool Valid(string? s)=>s is Global or Resume or NextUp;
    public static bool Enabled(Config c,string s)=>s switch {Global=>c.HideEnabled,Resume=>c.ResumeEnabled,NextUp=>c.NextUpEnabled,_=>false};
}
public sealed record Entry(Guid ItemId,string Scope,DateTimeOffset Created);
public sealed class State
{
    public Dictionary<Guid,List<Entry>> Users {get;set;}=[];
    public Dictionary<string,long> Actions {get;set;}=[];
}
public sealed class StateStore
{
    private readonly string path;
    private readonly object gate=new();
    private State state;
    private bool corrupt;
    public StateStore(IServerApplicationPaths paths,ILogger<StateStore> log):this(Path.Combine(paths.DataPath,"WatchControl","state.json"),log){}
    public StateStore(string path,ILogger log)
    {
        this.path=path;
        try
        {
            state=File.Exists(path)?JsonSerializer.Deserialize<State>(File.ReadAllText(path))??throw new InvalidDataException("État vide."):new();
            if(state.Users==null||state.Actions==null||state.Users.Values.Any(l=>l==null||l.Any(e=>e==null||e.ItemId==Guid.Empty||!Scopes.Valid(e.Scope))))throw new InvalidDataException("État invalide.");
        }
        catch(Exception e){state=new();corrupt=true;log.LogError(e,"Watch Control: état illisible, fichier préservé.");}
    }
    private void Check(){if(corrupt)throw new InvalidOperationException("État Watch Control illisible, fichier préservé.");}
    private State Clone()=>new(){Users=state.Users.ToDictionary(x=>x.Key,x=>x.Value.ToList()),Actions=new(state.Actions)};
    private void Commit(State next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(next));
        File.Move(temp,path,true);state=next;
    }
    private static void Count(State s,string key,int count=1)=>s.Actions[key]=s.Actions.GetValueOrDefault(key)+count;
    public Entry[] Read(Guid user){lock(gate){Check();return state.Users.TryGetValue(user,out var list)?list.ToArray():[];}}
    public Guid[] HiddenFor(Guid[] users){lock(gate){Check();return users.Distinct().SelectMany(id=>state.Users.GetValueOrDefault(id)??[]).Where(x=>x.Scope==Scopes.Global).Select(e=>e.ItemId).Distinct().ToArray();}}
    public bool Set(Guid user,Guid item,string scope,bool hide)
    {
        if(user==Guid.Empty||item==Guid.Empty||!Scopes.Valid(scope))throw new ArgumentException("Référence invalide.");
        lock(gate)
        {
            Check();
            bool found=state.Users.TryGetValue(user,out var existing)&&existing.Exists(e=>e.ItemId==item&&e.Scope==scope);
            if(found==hide)return false;
            var n=Clone();
            if(!n.Users.TryGetValue(user,out var list))n.Users[user]=list=[];
            if(hide)list.Add(new(item,scope,DateTimeOffset.UtcNow));else list.RemoveAll(e=>e.ItemId==item&&e.Scope==scope);
            if(list.Count==0)n.Users.Remove(user);
            Count(n,(hide?"add:":"restore:")+scope);Commit(n);return true;
        }
    }
    public int Playback(Guid user,Guid item,Guid? series)
    {
        lock(gate)
        {
            Check();
            if(!state.Users.TryGetValue(user,out var old)||!old.Any(e=>e.Scope!=Scopes.Global&&(e.ItemId==item||e.ItemId==series)))return 0;
            var n=Clone();var list=n.Users[user];
            int removed=list.RemoveAll(e=>e.Scope!=Scopes.Global&&(e.ItemId==item||e.ItemId==series));
            if(list.Count==0)n.Users.Remove(user);
            Count(n,"autoRestore:playback",removed);
            Commit(n);return removed;
        }
    }
    public object Stats()
    {
        lock(gate){Check();return new{users=state.Users.Count,global=state.Users.Values.Sum(l=>l.Count(e=>e.Scope==Scopes.Global)),resume=state.Users.Values.Sum(l=>l.Count(e=>e.Scope==Scopes.Resume)),nextUp=state.Users.Values.Sum(l=>l.Count(e=>e.Scope==Scopes.NextUp)),actions=new Dictionary<string,long>(state.Actions)};}
    }
    public int Cleanup(Func<Guid,bool> userExists,Func<Guid,bool> itemExists,CancellationToken ct=default)
    {
        // Snapshot under lock, query Jellyfin outside it. A failed/cancelled lookup never commits.
        Dictionary<Guid,Entry[]> snapshot;
        lock(gate){Check();snapshot=state.Users.ToDictionary(x=>x.Key,x=>x.Value.ToArray());}
        var checkedItems=new Dictionary<Guid,bool>();
        var missing=new Dictionary<Guid,HashSet<Entry>>();
        foreach(var (id,entries) in snapshot)
        {
            ct.ThrowIfCancellationRequested();
            bool exists=userExists(id);
            foreach(var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                bool present=false;
                if(exists&&!checkedItems.TryGetValue(entry.ItemId,out present))
                    checkedItems[entry.ItemId]=present=itemExists(entry.ItemId);
                if(!present)
                {
                    if(!missing.TryGetValue(id,out var set))missing[id]=set=new(ReferenceEqualityComparer.Instance);
                    set.Add(entry);
                }
            }
        }
        lock(gate)
        {
            Check();ct.ThrowIfCancellationRequested();
            if(missing.Count==0)return 0;
            var n=Clone();int removed=0;
            foreach(var (id,entries) in missing)
            {
                if(!n.Users.TryGetValue(id,out var list))continue;
                // Compare the original immutable entry instances; preserve newly added entries.
                removed+=list.RemoveAll(entries.Contains);
                if(list.Count==0)n.Users.Remove(id);
            }
            ct.ThrowIfCancellationRequested();
            if(removed>0)Commit(n);
            return removed;
        }
    }
    public int Reset(string category)
    {
        if(category!="stats"&&!Scopes.Valid(category))throw new ArgumentException("Catégorie invalide.");
        lock(gate)
        {
            Check();
            if(category=="stats"&&state.Actions.Count==0)return 0;
            if(category!="stats"&&!state.Users.Values.Any(l=>l.Any(e=>e.Scope==category)))return 0;
            var n=Clone();int removed=0;
            if(category=="stats"){n.Actions.Clear();Commit(n);return 0;}
            foreach(var (id,list) in n.Users.ToArray()){removed+=list.RemoveAll(e=>e.Scope==category);if(list.Count==0)n.Users.Remove(id);}
            Commit(n);return removed;
        }
    }
}
// Public in-process integration contract. Other server plugins already execute with server privileges.
public static class WatchControlApi
{
    internal static StateStore? Store {get;set;}
    public static IEnumerable<Guid> GetHiddenItemIds(Guid userId)=>GetHiddenItemIds([userId]);
    public static IEnumerable<Guid> GetHiddenItemIds(Guid[] userIds)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if(Plugin.Instance?.Configuration.HideEnabled==false)return [];
        return (Store??throw new InvalidOperationException("Watch Control indisponible.")).HiddenFor(userIds);
    }
}
public static class MovieNightBridge
{
    public static IEnumerable<Guid> GetHiddenItemIds(Guid[] userIds)=>WatchControlApi.GetHiddenItemIds(userIds);
}
