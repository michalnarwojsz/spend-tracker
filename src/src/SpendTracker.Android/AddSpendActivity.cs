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
    private LinearLayout _splitList = null!;
    private TextView _splitRemainder = null!;
    private readonly List<SplitRow> _parts = [];
    private int _remainderColor;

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
        _splitList = FindViewById<LinearLayout>(Resource.Id.split_list)!;
        _splitRemainder = FindViewById<TextView>(Resource.Id.split_remainder)!;
        _remainderColor = _splitRemainder.CurrentTextColor;
        FindViewById<Button>(Resource.Id.split_add)!.Click += (_, _) => AddPart();
        _amount.TextChanged += (_, _) => UpdateRemainder();

        _category.Adapter = CategoryAdapter();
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

    private ArrayAdapter<string> CategoryAdapter()
    {
        var adapter = new ArrayAdapter<string>(
            this, global::Android.Resource.Layout.SimpleSpinnerItem, SpendCategory.All.Select(c => c.Header).ToList());
        adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        return adapter;
    }

    private void OnCategorySelected(object? sender, AdapterView.ItemSelectedEventArgs e)
    {
        UpdateDescriptionBox();
        UpdateRemainder();
        ShowError(null);
    }

    // ---- Split bill ----

    /// <summary>Adds a part of the bill that goes to another category, taken out of the bill's amount.</summary>
    private void AddPart()
    {
        var view = LayoutInflater.Inflate(Resource.Layout.item_split, _splitList, false)!;
        var row = new SplitRow(
            view,
            view.FindViewById<TextView>(Resource.Id.split_title)!,
            view.FindViewById<Spinner>(Resource.Id.split_category)!,
            view.FindViewById<EditText>(Resource.Id.split_amount)!,
            view.FindViewById<EditText>(Resource.Id.split_description)!);

        row.Category.Adapter = CategoryAdapter();
        // Things bought with the groceries are mostly one-off, so a part starts in "Ekstra (jednorazowe)".
        var start = SelectedCategory == SpendCategory.Other ? SpendCategory.Daily : SpendCategory.Other;
        row.Category.SetSelection(IndexOf(start), false);
        row.Category.ItemSelected += (_, _) =>
        {
            UpdatePartDescription(row);
            ShowError(null);
        };
        row.Amount.TextChanged += (_, _) => UpdateRemainder();
        row.Amount.EditorAction += OnEditorAction;
        row.Description.EditorAction += OnEditorAction;
        view.FindViewById<Button>(Resource.Id.split_remove)!.Click += (_, _) =>
        {
            _parts.Remove(row);
            _splitList.RemoveView(row.View);
            UpdatePartTitles();
            UpdateRemainder();
            _amount.RequestFocus();
        };

        _parts.Add(row);
        _splitList.AddView(view);
        UpdatePartDescription(row);
        UpdatePartTitles();
        UpdateRemainder();
        row.Amount.RequestFocus();
    }

    private static int IndexOf(SpendCategory category)
    {
        for (var index = 0; index < SpendCategory.All.Count; index++)
        {
            if (SpendCategory.All[index] == category)
            {
                return index;
            }
        }

        return 0;
    }

    private static SpendCategory CategoryAt(Spinner spinner)
        => SpendCategory.All[Math.Clamp(spinner.SelectedItemPosition, 0, SpendCategory.All.Count - 1)];

    /// <summary>Like the bill's own description box: usable only for a category with descriptions.</summary>
    private void UpdatePartDescription(SplitRow row)
    {
        var hasDescription = CategoryAt(row.Category).HasDescription;
        row.Description.Enabled = hasDescription;
        row.Description.Alpha = hasDescription ? 1f : 0.4f;

        var imeAction = hasDescription ? ImeAction.Next : ImeAction.Done;
        if (row.Amount.ImeOptions != imeAction)
        {
            row.Amount.ImeOptions = imeAction;
            if (row.Amount.HasFocus)
            {
                ((InputMethodManager?)GetSystemService(InputMethodService))?.RestartInput(row.Amount);
            }
        }
    }

    private void UpdatePartTitles()
    {
        for (var index = 0; index < _parts.Count; index++)
        {
            _parts[index].Title.Text = $"Part {index + 1}, taken out of the bill";
        }
    }

    /// <summary>The parts to save. A part left fully empty is skipped, as if it had not been added.</summary>
    private List<(SplitRow Row, SplitPart Part)> FilledParts()
        => _parts
            .Where(row => !string.IsNullOrWhiteSpace(row.Amount.Text) || !string.IsNullOrWhiteSpace(row.Description.Text))
            .Select(row =>
            {
                var category = CategoryAt(row.Category);
                return (row, new SplitPart(category, row.Amount.Text, category.HasDescription ? row.Description.Text : null));
            })
            .ToList();

    /// <summary>Shows, while typing, what stays in the bill's own category.</summary>
    private void UpdateRemainder()
    {
        if (_parts.Count == 0)
        {
            _splitRemainder.Visibility = ViewStates.Gone;
            return;
        }

        var typed = _parts.Select(row => row.Amount.Text).Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        var check = BillSplit.Check(_amount.Text, typed);
        var message = QueueMessages.Remainder(check, SelectedCategory);
        _splitRemainder.Text = message ?? string.Empty;
        _splitRemainder.Visibility = message is null ? ViewStates.Gone : ViewStates.Visible;
        // Red like the error line when the parts are more than the bill.
        _splitRemainder.SetTextColor(new global::Android.Graphics.Color(
            check.Problem == SplitProblem.PartsExceedTotal ? _error.CurrentTextColor : _remainderColor));
    }

    /// <summary>The views of one part.</summary>
    private sealed record SplitRow(View View, TextView Title, Spinner Category, EditText Amount, EditText Description);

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
        var parts = FilledParts();
        QueueResult result;
        try
        {
            result = queue.Enqueue(
                category, _amount.Text, category.HasDescription ? _description.Text : null, parts.Select(item => item.Part).ToList());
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
            if (result is { Status: QueueStatus.InvalidPartAmount, PartIndex: { } index } && index < parts.Count)
            {
                parts[index].Row.Amount.RequestFocus();
            }
            else
            {
                _amount.RequestFocus();
            }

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
