using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Tasks;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Mvc;
using System.Runtime.Loader;
using System.Reflection;
using System.Text.Json;

namespace Jellyfin.Plugin.WatchControl;
public sealed class Config : BasePluginConfiguration
{
    public bool HideEnabled {get;set;} = true;
    public bool ResumeEnabled {get;set;} = true;
    public bool NextUpEnabled {get;set;} = true;
    public bool ProgressEnabled {get;set;} = true;
    public bool SeriesProgressEnabled {get;set;} = true;
    // Jellyfin already provides a Next Up cutoff. Only Resume has an optional cutoff here.
    public bool ResumeExpiryEnabled {get;set;} = true;
    public int ResumeExpiryDays {get;set;} = 365;
}
public sealed class Plugin : BasePlugin<Config>, IHasWebPages
{
    public Plugin(IApplicationPaths paths, IXmlSerializer serializer):base(paths,serializer){Instance=this;}
    public static Plugin? Instance {get;private set;}
    public const string PluginGuid = "a41b1d87-ac5d-4c0b-a8c0-6a906c570a58";
    public override Guid Id => new(PluginGuid);
    public override string Name => "Watch Control";
    public override string Description => "Masquage personnel, retrait de reprise et informations de progression.";
    public IEnumerable<PluginPageInfo> GetPages() => [new(){Name=Name,EmbeddedResourcePath="WatchControl.config.html"}];
}
public sealed class Services : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost host)
    {
        services.AddSingleton<StateStore>();
        services.AddSingleton<MediaService>();
        services.AddSingleton<CleanupService>();
        services.AddSingleton<IScheduledTask,CleanupTask>();
        services.AddScoped<HiddenFilter>();
        services.Configure<MvcOptions>(options=>options.Filters.AddService<HiddenFilter>());
        services.AddHostedService<Registration>();
        services.AddHostedService<PlaybackObserver>();
    }
}
public sealed class Registration(ILogger<Registration> logger) : BackgroundService
{
    private static bool Register(string plugin,string method,object data)
    {
        var type=AssemblyLoadContext.All.SelectMany(c=>c.Assemblies).Select(a=>a.GetType(plugin)).FirstOrDefault(t=>t!=null);
        var m=type?.GetMethods(BindingFlags.Public|BindingFlags.Static).FirstOrDefault(x=>x.Name==method&&x.GetParameters().Length==1&&x.GetParameters()[0].ParameterType.FullName=="Newtonsoft.Json.Linq.JObject");
        if(m==null)return false;
        var parse=m.GetParameters()[0].ParameterType.GetMethod("Parse",[typeof(string)])!;
        return m.Invoke(null,[parse.Invoke(null,[JsonSerializer.Serialize(data)])]) is not false;
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        bool page=false,script=false;
        using var reader=new StreamReader(typeof(Plugin).Assembly.GetManifestResourceStream("WatchControl.watch-control.js")!);
        var js=await reader.ReadToEndAsync(ct);
        for(int i=0;i<30&&!ct.IsCancellationRequested;i++)
        {
            try {if(!page)page=Register("Jellyfin.Plugin.PluginPages.PluginInterface","RegisterPage",new{Id="watch-control",Url="/WatchControl/page",DisplayText="Contenus masqués",Icon="visibility_off",Version=3});} catch(Exception e){logger.LogDebug(e,"Watch Control: Plugin Pages");}
            try {if(!script)script=Register("Jellyfin.Plugin.JavaScriptInjector.PluginInterface","RegisterScript",new{id="watch-control",name="Watch Control",script=js,enabled=true,requiresAuthentication=true,pluginId=Plugin.PluginGuid,pluginName="Watch Control",pluginVersion="1.0.0.0"});} catch(Exception e){logger.LogDebug(e,"Watch Control: Injector");}
            if(page&&script)break;
            await Task.Delay(5000,ct);
        }
        logger.LogInformation("Watch Control: Plugin Pages={Page}; JavaScript Injector={Script}",page,script);
    }
}
