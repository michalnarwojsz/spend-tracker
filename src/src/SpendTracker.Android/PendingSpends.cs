using Android;
using Android.Content;
using Android.Content.PM;
using AndroidX.Work;
using Java.Util.Concurrent;
using SpendTracker.Core;

namespace SpendTracker.Android;

/// <summary>
/// The spends kept on the phone: the one store of the app, the background sending, and the notifications
/// about entries that need the user.
/// </summary>
internal static class PendingSpends
{
    private const string FileName = "pending-spends.json";
    private const string WorkName = "send-spends";
    private const string ChannelId = "spend-problems";

    private static readonly Lock s_lock = new();
    private static JsonFileSpendStore? s_store;

    /// <summary>The store of the app. Reading it needs no network and no key, so the pop-up can use it at once.</summary>
    public static JsonFileSpendStore Store(Context context)
    {
        lock (s_lock)
        {
            return s_store ??= new JsonFileSpendStore(Path.Combine(context.FilesDir!.AbsolutePath, FileName));
        }
    }

    public static SpendQueue Queue(Context context) => new(Store(context), TimeProvider.System);

    /// <summary>
    /// Asks Android to send the entries as soon as there is a connection, also when the app is closed.
    /// Sends run one after another, never two at once.
    /// </summary>
    public static void SendSoon(Context context)
    {
        var constraints = new Constraints.Builder()
            .SetRequiredNetworkType(NetworkType.Connected!)
            .Build();
        var request = (OneTimeWorkRequest)new OneTimeWorkRequest.Builder(Java.Lang.Class.FromType(typeof(SendSpendsWorker)))
            .SetConstraints(constraints)
            .SetBackoffCriteria(BackoffPolicy.Exponential!, 30, TimeUnit.Seconds!)
            .SetExpedited(OutOfQuotaPolicy.RunAsNonExpeditedWorkRequest!)
            .Build();

        // A send that is running or waiting for the connection keeps going; this one runs after it,
        // so an entry added during a send is not left behind.
        WorkManager.GetInstance(context).EnqueueUniqueWork(WorkName, ExistingWorkPolicy.AppendOrReplace!, request);
    }

    /// <summary>Tells the user about entries that need them. Does nothing when notifications are not allowed.</summary>
    public static void Notify(Context context, IReadOnlyList<PendingSpend> problems)
    {
        if (problems.Count == 0
            || context.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted
            || context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
        {
            return;
        }

        manager.CreateNotificationChannel(
            new NotificationChannel(ChannelId, QueueMessages.NotificationChannel, NotificationImportance.Default));

        var openApp = PendingIntent.GetActivity(
            context,
            0,
            new Intent(context, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        foreach (var entry in problems)
        {
            var text = QueueMessages.Explain(entry);
            var notification = new Notification.Builder(context, ChannelId)
                .SetSmallIcon(Resource.Drawable.appicon_monochrome)!
                .SetContentTitle(QueueMessages.NotificationTitle(entry))!
                .SetContentText(text)!
                .SetStyle(new Notification.BigTextStyle().BigText(text))!
                .SetContentIntent(openApp)!
                .SetAutoCancel(true)!
                .Build();
            // One notification per entry; a newer one about the same entry replaces the older.
            manager.Notify(entry.Id.GetHashCode(), notification);
        }
    }
}

/// <summary>Sends the spends kept on the phone. Android runs it when there is a connection.</summary>
[global::Android.Runtime.Register("com.spendtracker.app.SendSpendsWorker")]
public sealed class SendSpendsWorker(Context context, WorkerParameters workerParams) : Worker(context, workerParams)
{
    // Android may stop a job and start the next one while the stopped one's code is still running. Both are in
    // this process, so this lock makes the second wait: two sends never run at once.
    private static readonly SemaphoreSlim s_sendLock = new(1, 1);

    public override Result DoWork()
    {
        var context = ApplicationContext!;
        SendReport report;
        s_sendLock.Wait();
        try
        {
            report = Task.Run(() => PendingSpends.Queue(context)
                    .SendAsync(AppConfig.Get(context).SpendSheet, CancellationToken.None))
                .GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // The app could not start sending, for example without its private files. The entries stay as they are.
            return Result.InvokeRetry()!;
        }
        finally
        {
            s_sendLock.Release();
        }

        PendingSpends.Notify(context, report.NewProblems);
        return (report.RetryLater ? Result.InvokeRetry() : Result.InvokeSuccess())!;
    }
}
