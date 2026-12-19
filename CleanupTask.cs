using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.WatchControl;

public sealed class CleanupService(StateStore store,IUserManager users,MediaService media,ILogger<CleanupService> log)
{
    public int Run(CancellationToken ct=default)
    {
        int removed=store.Cleanup(id=>users.GetUserById(id)!=null,id=>media.Find(id)!=null,ct);
        log.LogInformation("Watch Control : nettoyage terminé, {Count} référence(s) obsolète(s) retirée(s).",removed);
        return removed;
    }
}

// Discovered by Jellyfin's scheduled task manager. No separate timer or background loop.
public sealed class CleanupTask(CleanupService cleanup):IScheduledTask
{
    public string Name=>"Nettoyer les références Watch Control";
    public string Key=>"WatchControlCleanup";
    public string Description=>"Retire uniquement les préférences liées aux médias ou utilisateurs supprimés.";
    public string Category=>"Watch Control";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()=>[new(){Type=TaskTriggerInfoType.DailyTrigger,TimeOfDayTicks=TimeSpan.FromHours(4).Ticks}];
    public Task ExecuteAsync(IProgress<double> progress,CancellationToken cancellationToken)
    {
        progress.Report(0);
        cleanup.Run(cancellationToken);
        progress.Report(100);
        return Task.CompletedTask;
    }
}
