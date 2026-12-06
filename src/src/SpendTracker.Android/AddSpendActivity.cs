using Android.Content.PM;
using Android.Views;
using Android.Views.InputMethods;
using Android.Window;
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
    // Handled here so that turning the phone does not restart the pop-up in the middle of a save.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class AddSpendActivity : Activity
{
    private Spinner _category = null!;
    private EditText _amount = null!;
    private EditText _description = null!;
    private TextView _error = null!;
    private Button _add = null!;
    private bool _inputEnabled = true;
    private readonly BackBlocker _backBlocker = new();

    // Shared by every pop-up of the app and touched on the screen thread only. A send goes on after its
    // pop-up is closed, so a new pop-up must not start a second send next to it: the two could pick the
    // same free row, or the same amount could be added twice.
    private static bool s_sending;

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
        _description.Enabled = _inputEnabled && hasDescription;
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

    private async void OnAddClicked(object? sender, EventArgs e) => await SendAsync();

    private async void OnEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        // "Next" is left to Android, which moves the focus from the amount to the description.
        e.Handled = e.ActionId == ImeAction.Done;
        if (e.Handled)
        {
            await SendAsync();
        }
    }

    private async Task SendAsync()
    {
        if (s_sending)
        {
            if (_amount.Enabled)
            {
                // The send in progress belongs to an earlier pop-up that is gone by now.
                ShowError(SpendMessages.StillSending);
            }

            return;
        }

        s_sending = true;
        SetInputEnabled(false);
        ShowError(null);
        SetClosingBlocked(true);

        var category = SelectedCategory;
        var amountText = _amount.Text;
        var description = category.HasDescription ? _description.Text : null;
        AddSpendResult result;
        try
        {
            // Off the screen thread, so reading the key and signing in cannot freeze the pop-up.
            result = await Task.Run(
                () => AppConfig.Get(Application.Context).AddSpend.AddAsync(category, amountText, description, CancellationToken.None));
        }
        catch (Exception)
        {
            // Something unexpected. It is not known whether anything was written, so say exactly that.
            result = new AddSpendResult(AddSpendStatus.Unknown, string.Empty, category);
        }

        s_sending = false;
        var message = SpendMessages.For(result);

        if (result.Status == AddSpendStatus.Saved)
        {
            Toast.MakeText(ApplicationContext, message, ToastLength.Long)?.Show();
            Finish();
            return;
        }

        if (IsFinishing || IsDestroyed)
        {
            // The pop-up was closed while sending. The outcome must still reach the user.
            Toast.MakeText(ApplicationContext, message, ToastLength.Long)?.Show();
            return;
        }

        SetClosingBlocked(false);
        ShowError(message);
        SetInputEnabled(true);
        _amount.RequestFocus();
    }

    /// <summary>While an amount is being sent, a tap outside the pop-up or the Back key must not close it.</summary>
    private void SetClosingBlocked(bool blocked)
    {
        SetFinishOnTouchOutside(!blocked);
        if (blocked)
        {
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityDefault, _backBlocker);
        }
        else
        {
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backBlocker);
        }
    }

    private void SetInputEnabled(bool enabled)
    {
        _inputEnabled = enabled;
        _category.Enabled = enabled;
        _amount.Enabled = enabled;
        _add.Enabled = enabled;
        UpdateDescriptionBox();
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? string.Empty;
        _error.Visibility = string.IsNullOrEmpty(message) ? ViewStates.Gone : ViewStates.Visible;
    }
}

/// <summary>Swallows the Back key while it is registered.</summary>
internal sealed class BackBlocker : Java.Lang.Object, IOnBackInvokedCallback
{
    public void OnBackInvoked()
    {
    }
}
