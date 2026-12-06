using Android.Appwidget;
using Android.Content;

namespace SpendTracker.Android;

/// <summary>The home screen button. Tapping it opens the pop-up.</summary>
[BroadcastReceiver(Label = "@string/app_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/spend_widget_info")]
public class SpendWidgetProvider : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null || appWidgetManager is null || appWidgetIds is null)
        {
            return;
        }

        var openPopup = new Intent(context, typeof(AddSpendActivity)).AddFlags(ActivityFlags.NewTask);
        var onClick = PendingIntent.GetActivity(
            context, 0, openPopup, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        foreach (var widgetId in appWidgetIds)
        {
            var views = new RemoteViews(context.PackageName, Resource.Layout.widget_spend);
            views.SetOnClickPendingIntent(Resource.Id.widget_button, onClick);
            appWidgetManager.UpdateAppWidget(widgetId, views);
        }
    }
}
