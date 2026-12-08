using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using SpendTracker.Core;

namespace SpendTracker.Android;

/// <summary>
/// The pop-up where an amount is typed: a sheet at the bottom of the screen, like a receipt. The bill's
/// category and amount on top, then the parts split off into other categories, then the round buttons.
/// </summary>
[Activity(
    Label = "@string/app_name",
    // Its own task, so the pop-up shows over whatever is on the screen and never pulls the landing screen up with it.
    TaskAffinity = "com.spendtracker.app.popup",
    Theme = "@style/PopupTheme",
    ExcludeFromRecents = true,
    // One pop-up at most: a second tap on the widget shows the open one instead of stacking a new one.
    LaunchMode = LaunchMode.SingleTask,
    WindowSoftInputMode = SoftInput.StateAlwaysVisible | SoftInput.AdjustResize,
    // Handled here so that turning the phone does not restart the pop-up and lose what was typed.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class AddSpendActivity : Activity
{
    // The first category, "Na życie", is the one used most, so every new pop-up starts with it.
    private SpendCategory _category = SpendCategory.Daily;
    private View _categoryPill = null!;
    private ImageView _categoryIcon = null!;
    private EditText _amount = null!;
    private EditText _description = null!;
    private TextView _error = null!;
    private LinearLayout _splitList = null!;
    private ImageView _remainderIcon = null!;
    private TextView _remainderAmount = null!;
    private readonly List<SplitRow> _parts = [];

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_add_spend);
        PlaceWindow();

        _categoryPill = FindViewById(Resource.Id.category_pill)!;
        _categoryIcon = FindViewById<ImageView>(Resource.Id.category_icon)!;
        _amount = FindViewById<EditText>(Resource.Id.amount)!;
        _description = FindViewById<EditText>(Resource.Id.description)!;
        _error = FindViewById<TextView>(Resource.Id.error)!;
        _splitList = FindViewById<LinearLayout>(Resource.Id.split_list)!;
        _remainderIcon = FindViewById<ImageView>(Resource.Id.remainder_icon)!;
        _remainderAmount = FindViewById<TextView>(Resource.Id.remainder_amount)!;

        _categoryPill.Click += (_, _) => CategoryLook.ShowPicker(this, _categoryPill, _category, SetCategory);
        FindViewById(Resource.Id.split_add)!.Click += (_, _) => AddPart();
        FindViewById(Resource.Id.add)!.Click += (_, _) => Save();
        _amount.TextChanged += (_, _) =>
        {
            UpdateRemainder();
            ShowError(null);
        };
        _amount.EditorAction += OnEditorAction;
        _description.EditorAction += OnEditorAction;

        SetCategory(_category);
        _amount.RequestFocus();
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        PlaceWindow();
    }

    /// <summary>A sheet across the full width at the bottom, sliding up with the keyboard.</summary>
    private void PlaceWindow()
    {
        var window = Window;
        if (window is null)
        {
            return;
        }

        window.SetBackgroundDrawable(new ColorDrawable(global::Android.Graphics.Color.Transparent));
        window.SetGravity(GravityFlags.Bottom);
        window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        window.SetWindowAnimations(global::Android.Resource.Style.AnimationInputMethod);
    }

    private void SetCategory(SpendCategory category)
    {
        _category = category;
        CategoryLook.Apply(this, _categoryIcon, category);
        CategoryLook.Apply(this, _remainderIcon, category);
        _categoryPill.ContentDescription = CategoryLook.ShortName(category);

        // The description box is there only for a category with a description column. The keyboard key of the
        // amount box then moves on to the description instead of saving.
        var hasDescription = category.HasDescription;
        _description.Visibility = hasDescription ? ViewStates.Visible : ViewStates.Gone;
        SetImeAction(_amount, hasDescription ? ImeAction.Next : ImeAction.Done);
        UpdateRemainder();
        ShowError(null);
    }

    private void SetImeAction(EditText box, ImeAction action)
    {
        if (box.ImeOptions == action)
        {
            return;
        }

        box.ImeOptions = action;
        if (box.HasFocus)
        {
            ((InputMethodManager?)GetSystemService(InputMethodService))?.RestartInput(box);
        }
    }

    // ---- Split bill ----

    /// <summary>Adds a part of the bill that goes to another category, taken out of the bill's amount.</summary>
    private void AddPart()
    {
        var view = LayoutInflater.Inflate(Resource.Layout.item_split, _splitList, false)!;
        // Things bought with the groceries are mostly one-off, so a part starts in "Ekstra (jednorazowe)".
        var start = _category == SpendCategory.Other ? SpendCategory.Daily : SpendCategory.Other;
        var row = new SplitRow(
            view,
            view.FindViewById<ImageView>(Resource.Id.split_category)!,
            view.FindViewById<EditText>(Resource.Id.split_amount)!,
            view.FindViewById<EditText>(Resource.Id.split_description)!,
            view.FindViewById(Resource.Id.split_spacer)!)
        {
            Category = start,
        };

        row.Icon.Click += (_, _) => CategoryLook.ShowPicker(this, row.Icon, row.Category, category =>
        {
            row.Category = category;
            UpdatePart(row);
            ShowError(null);
        });
        row.Amount.TextChanged += (_, _) =>
        {
            UpdateRemainder();
            ShowError(null);
        };
        row.Amount.EditorAction += OnEditorAction;
        row.Description.EditorAction += OnEditorAction;
        view.FindViewById(Resource.Id.split_remove)!.Click += (_, _) =>
        {
            _parts.Remove(row);
            _splitList.RemoveView(row.View);
            _splitList.Visibility = _parts.Count == 0 ? ViewStates.Gone : ViewStates.Visible;
            UpdateRemainder();
            ShowError(null);
            _amount.RequestFocus();
        };

        _parts.Add(row);
        _splitList.AddView(view);
        _splitList.Visibility = ViewStates.Visible;
        UpdatePart(row);
        UpdateRemainder();
        // A part is usually typed in its description first ("Clothes"), then its amount.
        (row.Category.HasDescription ? row.Description : row.Amount).RequestFocus();
    }

    /// <summary>Like the bill's own description box: there only for a category with descriptions.</summary>
    private void UpdatePart(SplitRow row)
    {
        CategoryLook.Apply(this, row.Icon, row.Category);
        var hasDescription = row.Category.HasDescription;
        row.Description.Visibility = hasDescription ? ViewStates.Visible : ViewStates.Gone;
        row.Spacer.Visibility = hasDescription ? ViewStates.Gone : ViewStates.Visible;
        if (!hasDescription && row.Description.HasFocus)
        {
            row.Amount.RequestFocus();
        }
    }

    /// <summary>The parts to save. A part left fully empty is skipped, as if it had not been added.</summary>
    private List<(SplitRow Row, SplitPart Part)> FilledParts()
        => _parts
            .Where(row => !string.IsNullOrWhiteSpace(row.Amount.Text)
                || (row.Category.HasDescription && !string.IsNullOrWhiteSpace(row.Description.Text)))
            .Select(row => (row, new SplitPart(
                row.Category, row.Amount.Text, row.Category.HasDescription ? row.Description.Text : null)))
            .ToList();

    /// <summary>Shows, while typing, what stays in the bill's own category; red when the parts are more than the bill.</summary>
    private void UpdateRemainder()
    {
        if (_parts.Count == 0)
        {
            return;
        }

        var typed = _parts.Select(row => row.Amount.Text).Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        var check = BillSplit.Check(_amount.Text, typed);
        _remainderAmount.Text = QueueMessages.RemainderAmount(check);
        _remainderAmount.SetTextColor(new global::Android.Graphics.Color(GetColor(
            check.Problem == SplitProblem.PartsExceedTotal ? Resource.Color.text_error : Resource.Color.text_primary)));
    }

    /// <summary>The views of one part, and the category chosen for it.</summary>
    private sealed record SplitRow(View View, ImageView Icon, EditText Amount, EditText Description, View Spacer)
    {
        public SpendCategory Category { get; set; } = SpendCategory.Other;
    }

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

        var category = _category;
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
