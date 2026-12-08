using Android.Content.PM;
using Android.Views;
using Android.Views.InputMethods;
using SpendTracker.Core;

namespace SpendTracker.Android;

/// <summary>The small pop-up where an amount is typed and sent to the spreadsheet.</summary>
[Activity(
    Label = "@string/app_name",
    // Its own task, so the pop-up shows over whatever is on the screen and never pulls the landing screen up with it.
    TaskAffinity = "com.spendtracker.app.popup",
    Theme = "@android:style/Theme.DeviceDefault.Dialog.NoActionBar",
    ExcludeFromRecents = true,
    // One pop-up at most: a second tap on the widget shows the open one instead of stacking a new one.
    LaunchMode = LaunchMode.SingleTask,
    WindowSoftInputMode = SoftInput.StateAlwaysVisible | SoftInput.AdjustResize,
    // Handled here so that turning the phone does not restart the pop-up and lose what was typed.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class AddSpendActivity : Activity
{
    private Spinner _category = null!;
    private EditText _amount = null!;
    private EditText _description = null!;
    private TextView _error = null!;
    private Button _add = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_add_spend);
        SetWidth();

        _category = FindViewById<Spinner>(Resource.Id.category)!;
        _amount = FindViewById<EditText>(Resource.Id.amount)!;
        _description = FindViewById<EditText>(Resource.Id.description)!;
        _error = FindViewById<TextView>(Resource.Id.error)!;
        _add = FindViewById<Button>(Resource.Id.add)!;

        var adapter = new ArrayAdapter<string>(
            this, global::Android.Resource.Layout.SimpleSpinnerItem, SpendCategory.All.Select(c => c.Header).ToList());
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _category.Adapter = adapter;
        // The first category, "Na życie", is the one used most, so every new pop-up starts with it.
        _category.SetSelection(0, false);
        _category.ItemSelected += OnCategorySelected;
        UpdateDescriptionBox();

        _add.Click += OnAddClicked;
        _amount.EditorAction += OnEditorAction;
        _description.EditorAction += OnEditorAction;
        _amount.RequestFocus();
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        SetWidth();
    }

    /// <summary>
    /// A dialog with no title bar is only as wide as its content, which would cut the longest category name.
    /// Most of the screen width leaves room for it.
    /// </summary>
    private void SetWidth()
    {
        var metrics = Resources?.DisplayMetrics;
        if (metrics is not null)
        {
            Window?.SetLayout((int)(metrics.WidthPixels * 0.9), ViewGroup.LayoutParams.WrapContent);
        }
    }

    private SpendCategory SelectedCategory
        => SpendCategory.All[Math.Clamp(_category.SelectedItemPosition, 0, SpendCategory.All.Count - 1)];

    private void OnCategorySelected(object? sender, AdapterView.ItemSelectedEventArgs e)
    {
        UpdateDescriptionBox();
        ShowError(null);
    }

    /// <summary>
    /// The description box can be used only for a category that has descriptions. The keyboard key of the
    /// amount box then moves on to the description instead of sending.
    /// </summary>
    private void UpdateDescriptionBox()
    {
        var hasDescription = SelectedCategory.HasDescription;
        _description.Enabled = hasDescription;
        _description.Alpha = hasDescription ? 1f : 0.4f;

        var imeAction = hasDescription ? ImeAction.Next : ImeAction.Done;
        if (_amount.ImeOptions != imeAction)
        {
            _amount.ImeOptions = imeAction;
            if (_amount.HasFocus)
            {
                ((InputMethodManager?)GetSystemService(InputMethodService))?.RestartInput(_amount);
            }
        }
    }

    private void OnAddClicked(object? sender, EventArgs e) => Save();

    private void OnEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        // "Next" is left to Android, which moves the focus from the amount to the description.
        e.Handled = e.ActionId == ImeAction.Done;
        if (e.Handled)
        {
            Save();
        }
    }

    /// <summary>
    /// Keeps the spend on the phone and closes at once. It goes to the spreadsheet in the background, so the
    /// pop-up never waits for the network.
    /// </summary>
    private void Save()
    {
        if (IsFinishing)
        {
            return;
        }

        var category = SelectedCategory;
        var queue = PendingSpends.Queue(ApplicationContext!);
        QueueResult result;
        try
        {
            result = queue.Enqueue(category, _amount.Text, category.HasDescription ? _description.Text : null);
        }
        catch (Exception)
        {
            // The phone's storage refused the file. Nothing was kept, and the pop-up stays so nothing is lost.
            ShowError(QueueMessages.NotKept);
            return;
        }

        if (result.Status != QueueStatus.Queued)
        {
            ShowError(QueueMessages.For(result));
            _amount.RequestFocus();
            return;
        }

        var needAttention = queue.Entries.Count(entry => entry.NeedsAttention);
        Toast.MakeText(ApplicationContext, QueueMessages.For(result, needAttention), ToastLength.Long)?.Show();
        try
        {
            PendingSpends.SendSoon(ApplicationContext!);
        }
        catch (Exception)
        {
            // The spend is kept. The landing screen and the next spend ask for a send again.
        }

        Finish();
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? string.Empty;
        _error.Visibility = string.IsNullOrEmpty(message) ? ViewStates.Gone : ViewStates.Visible;
    }
}
