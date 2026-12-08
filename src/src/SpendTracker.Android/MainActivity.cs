using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using AndroidX.SwipeRefreshLayout.Widget;
using SpendTracker.Core;
using AndroidColor = Android.Graphics.Color;
using AndroidUri = Android.Net.Uri;

namespace SpendTracker.Android;

/// <summary>
/// The landing screen. Shows the sheet of the current month and opens it in Google Sheets,
/// lists the regular payments of the month and saves the amounts of the ones not paid yet,
/// and creates the sheet for the next month.
/// </summary>
[Activity(
    Label = "@string/app_name",
    MainLauncher = true,
    Theme = "@style/AppTheme",
    WindowSoftInputMode = SoftInput.AdjustResize,
    // Handled here so that turning the phone does not restart the screen in the middle of a save.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    private const string SheetsPackage = "com.google.android.apps.docs.editors.sheets";

    // Shared by every copy of the screen and touched on the screen thread only. Creating and saving go on
    // after the screen is closed, so a new screen must not start a second one next to it.
    private static bool s_creating;
    private static bool s_paying;

    private SwipeRefreshLayout _swipeRefresh = null!;
    private View _monthCard = null!;
    private TextView _monthCaption = null!;
    private View _backToCurrent = null!;
    // The newest sheet is the first one in the spreadsheet, so left goes to newer months and right to older ones.
    private View _newerMonth = null!;
    private View _olderMonth = null!;
    private TextView _monthName = null!;
    private TextView _monthHint = null!;
    private TextView _paymentsSummary = null!;
    private TextView _paymentsMessage = null!;
    private TextView _paymentsError = null!;
    private LinearLayout _unpaidList = null!;
    private View _paidGroup = null!;
    private View _paidHeader = null!;
    private TextView _paidTitle = null!;
    private View _paidChevron = null!;
    private LinearLayout _paidList = null!;
    private View _createNext = null!;
    private TextView _createNextText = null!;
    private TextView _status = null!;
    private View _pendingGroup = null!;
    private TextView _pendingCount = null!;
    private LinearLayout _pendingList = null!;

    private MonthOverview? _overview;
    private RegularPaymentsResult? _payments;

    // The month on the screen, as the first day of it. Null means "today's month, whatever it is".
    private DateOnly? _shownMonth;
    private bool _paidExpanded;
    private string? _renderedSheet;
    private int _refreshNumber;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        _monthCard = FindViewById<View>(Resource.Id.month_card)!;
        _monthCaption = FindViewById<TextView>(Resource.Id.month_caption)!;
        _backToCurrent = FindViewById<View>(Resource.Id.back_to_current)!;
        _newerMonth = FindViewById<View>(Resource.Id.month_left)!;
        _olderMonth = FindViewById<View>(Resource.Id.month_right)!;
        _monthName = FindViewById<TextView>(Resource.Id.month_name)!;
        _monthHint = FindViewById<TextView>(Resource.Id.month_hint)!;
        _paymentsSummary = FindViewById<TextView>(Resource.Id.payments_summary)!;
        _paymentsMessage = FindViewById<TextView>(Resource.Id.payments_message)!;
        _paymentsError = FindViewById<TextView>(Resource.Id.payments_error)!;
        _unpaidList = FindViewById<LinearLayout>(Resource.Id.unpaid_list)!;
        _paidGroup = FindViewById<View>(Resource.Id.paid_group)!;
        _paidHeader = FindViewById<View>(Resource.Id.paid_header)!;
        _paidTitle = FindViewById<TextView>(Resource.Id.paid_title)!;
        _paidChevron = FindViewById<View>(Resource.Id.paid_chevron)!;
        _paidList = FindViewById<LinearLayout>(Resource.Id.paid_list)!;
        _createNext = FindViewById<View>(Resource.Id.create_next)!;
        _createNextText = FindViewById<TextView>(Resource.Id.create_next_text)!;
        _status = FindViewById<TextView>(Resource.Id.status)!;
        _pendingGroup = FindViewById<View>(Resource.Id.pending_group)!;
        _pendingCount = FindViewById<TextView>(Resource.Id.pending_count)!;
        _pendingList = FindViewById<LinearLayout>(Resource.Id.pending_list)!;

        _swipeRefresh = FindViewById<SwipeRefreshLayout>(Resource.Id.swipe_refresh)!;
        _swipeRefresh.SetColorSchemeResources(Resource.Color.brand);
        _swipeRefresh.SetProgressBackgroundColorSchemeResource(Resource.Color.refresh_circle);
        _swipeRefresh.Refresh += OnSwipedDown;

        _monthCard.Click += OnMonthCardClicked;
        _newerMonth.Click += async (_, _) => await ShowMonthAsync(_overview?.After(ShownMonth)?.Month);
        _olderMonth.Click += async (_, _) => await ShowMonthAsync(_overview?.Before(ShownMonth)?.Month);
        _backToCurrent.Click += async (_, _) => await ShowMonthAsync(CurrentMonth);
        _paidHeader.Click += OnPaidHeaderClicked;
        _createNext.Click += OnCreateNextClicked;

        // Problems with spends sent in the background are told by notification.
        if (CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 0);
        }
    }

    protected override async void OnResume()
    {
        base.OnResume();
        PendingSpends.Store(this).Changed += OnPendingChanged;
        RenderPending();
        SendPendingIfAny();
        // Every time the screen comes back: the month may have changed, or the spreadsheet.
        await RefreshAsync();
    }

    protected override void OnPause()
    {
        PendingSpends.Store(this).Changed -= OnPendingChanged;
        base.OnPause();
    }

    private async void OnSwipedDown(object? sender, EventArgs e)
    {
        SendPendingIfAny();
        await RefreshAsync();
        _swipeRefresh.Refreshing = false;
    }

    private static DateOnly CurrentMonth
    {
        get
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            return new DateOnly(today.Year, today.Month, 1);
        }
    }

    private DateOnly ShownMonth => _shownMonth ?? CurrentMonth;

    /// <summary>Only the sheet of today's month can be changed from the app.</summary>
    private bool ShownMonthIsCurrent => ShownMonth == CurrentMonth;

    /// <summary>Puts another month on the screen. Null (no such month) does nothing.</summary>
    private async Task ShowMonthAsync(DateOnly? month)
    {
        if (month is not { } target || target == ShownMonth)
        {
            return;
        }

        _shownMonth = target == CurrentMonth ? null : target;
        // A past month is most likely fully paid, so its paid list is shown open.
        _paidExpanded = target < CurrentMonth;
        _payments = null;
        ShowText(_paymentsError, null);
        Render();
        RenderPayments();
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var number = ++_refreshNumber;
        var currentName = MonthSheetName.For(CurrentMonth);
        var shownName = MonthSheetName.For(ShownMonth);
        if (_overview is null || _overview.CurrentSheetName != currentName)
        {
            // The month has changed, or nothing was read yet. The name needs no network, so it is on the screen at once.
            _overview = null;
            _payments = null;
            Render();
            RenderPayments();
        }

        // Off the screen thread, so reading the key and signing in cannot freeze the screen.
        var overviewTask = Task.Run(async () =>
        {
            try
            {
                return await AppConfig.Get(Application.Context).Months.GetOverviewAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                return new MonthOverview(MonthOverviewStatus.Failed, currentName);
            }
        });
        var paymentsTask = Task.Run(async () =>
        {
            try
            {
                return await AppConfig.Get(Application.Context).Payments.GetAsync(shownName, CancellationToken.None);
            }
            catch (Exception)
            {
                return new RegularPaymentsResult(RegularPaymentsStatus.Failed, shownName, []);
            }
        });

        var overview = await overviewTask;
        var payments = await paymentsTask;
        if (number != _refreshNumber || IsDestroyed)
        {
            return;
        }

        _overview = overview;
        Render();

        // While an amount is on its way the list stays as it is; it is read again when the save ends.
        if (!s_paying && !payments.SameAs(_payments))
        {
            _payments = payments;
            RenderPayments();
        }
    }

    private void Render()
    {
        var shown = ShownMonth;
        var shownName = MonthSheetName.For(shown);
        var isCurrent = ShownMonthIsCurrent;

        _monthName.Text = shownName;
        _monthCaption.Text = MonthMessages.Caption(shown, CurrentMonth);
        _monthHint.Text = _overview is null
            ? MonthMessages.Checking
            : MonthMessages.Hint(_overview, _overview.Find(shown) is not null);
        _monthCard.ContentDescription = $"{shownName}. {MonthMessages.TapToOpen}";
        _monthCard.SetBackgroundResource(isCurrent ? Resource.Drawable.month_card : Resource.Drawable.month_card_past);
        _backToCurrent.Visibility = isCurrent ? ViewStates.Gone : ViewStates.Visible;
        SetEnabled(_newerMonth, _overview?.After(shown) is not null);
        SetEnabled(_olderMonth, _overview?.Before(shown) is not null);

        var nextName = _overview?.NextSheetName;
        _createNextText.Text = s_creating ? MonthMessages.Creating : MonthMessages.CreateButton(nextName);
        SetEnabled(_createNext, !s_creating && nextName is not null);

        if (_overview is { Status: MonthOverviewStatus.Ok, LatestSheetName: null })
        {
            ShowStatus(MonthMessages.NoMonthSheets, isError: true);
        }
    }

    private static void SetEnabled(View view, bool enabled)
    {
        view.Enabled = enabled;
        view.Alpha = enabled ? 1f : 0.4f;
    }

    // ---- Regular payments ----

    private void RenderPayments()
    {
        // Amounts typed but not saved yet survive a redraw of the list.
        var typed = new Dictionary<(int Column, int Row), string>();
        var sameSheet = _payments is not null && _payments.SheetName == _renderedSheet;
        _renderedSheet = _payments?.SheetName;
        for (var index = 0; sameSheet && index < _unpaidList.ChildCount; index++)
        {
            if (_unpaidList.GetChildAt(index) is { Tag: PaymentTag tag } row
                && row.FindViewById<EditText>(Resource.Id.payment_amount)?.Text is { Length: > 0 } text)
            {
                typed[(tag.Payment.Column, tag.Payment.Row)] = text;
            }
        }

        _unpaidList.RemoveAllViews();
        _paidList.RemoveAllViews();

        var editable = ShownMonthIsCurrent;
        var payments = _payments;
        var message = payments is null ? MonthMessages.Checking : PaymentMessages.Problem(payments);
        if (payments is null || message is not null)
        {
            _paymentsSummary.Text = string.Empty;
            ShowText(_paymentsMessage, message);
            _unpaidList.Visibility = ViewStates.Gone;
            _paidGroup.Visibility = ViewStates.Gone;
            return;
        }

        var unpaid = payments.Unpaid.ToList();
        var paid = payments.Paid.ToList();
        _paymentsSummary.Text = payments.Payments.Count > 0 ? PaymentMessages.Summary(payments) : string.Empty;
        ShowText(_paymentsMessage, payments.Payments.Count == 0 ? PaymentMessages.NoPayments
            : unpaid.Count == 0 ? PaymentMessages.AllPaid
            : null);

        foreach (var payment in unpaid)
        {
            AddDividerIfNeeded(_unpaidList);
            _unpaidList.AddView(CreateUnpaidRow(
                payments.SheetName, payment, editable, typed.GetValueOrDefault((payment.Column, payment.Row))));
        }

        foreach (var payment in paid)
        {
            var row = LayoutInflater.Inflate(Resource.Layout.item_paid, _paidList, false)!;
            row.FindViewById<TextView>(Resource.Id.payment_name)!.Text = payment.Name;
            row.FindViewById<TextView>(Resource.Id.payment_amount)!.Text = payment.AmountShown;
            _paidList.AddView(row);
        }

        _unpaidList.Visibility = unpaid.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        _paidGroup.Visibility = paid.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        _paidTitle.Text = PaymentMessages.PaidHeader(paid.Count);
        ShowPaidList();
    }

    private View CreateUnpaidRow(string sheetName, RegularPayment payment, bool editable, string? typedText)
    {
        var row = LayoutInflater.Inflate(Resource.Layout.item_unpaid, _unpaidList, false)!;
        row.Tag = new PaymentTag(payment);
        row.FindViewById<TextView>(Resource.Id.payment_name)!.Text = payment.Name;

        var box = row.FindViewById<EditText>(Resource.Id.payment_amount)!;
        var action = row.FindViewById<View>(Resource.Id.payment_action)!;
        var save = row.FindViewById<View>(Resource.Id.payment_save)!;
        var saving = row.FindViewById<View>(Resource.Id.payment_saving)!;

        // The box has the color of the cell in the spreadsheet.
        var background = new GradientDrawable();
        background.SetColor(AndroidColor.ParseColor(payment.Background));
        background.SetCornerRadius(12 * (Resources?.DisplayMetrics?.Density ?? 1f));
        box.Background = background;
        box.ContentDescription = payment.Name;

        if (!editable)
        {
            // Another month than today's: the box only shows that nothing was paid.
            box.Hint = PaymentMessages.NotPaid;
            box.Enabled = false;
            box.Focusable = false;
            return row;
        }

        box.TextChanged += (_, _) =>
        {
            if (box.Enabled)
            {
                action.Visibility = string.IsNullOrWhiteSpace(box.Text) ? ViewStates.Gone : ViewStates.Visible;
            }
        };
        box.Text = typedText ?? string.Empty;

        box.EditorAction += async (_, e) =>
        {
            e.Handled = e.ActionId == ImeAction.Done;
            if (e.Handled)
            {
                await PayAsync(sheetName, payment, box, save, saving);
            }
        };
        save.Click += async (_, _) => await PayAsync(sheetName, payment, box, save, saving);
        return row;
    }

    private async Task PayAsync(string sheetName, RegularPayment payment, EditText box, View save, View saving)
    {
        if (s_paying)
        {
            ShowText(_paymentsError, PaymentMessages.StillSaving);
            return;
        }

        s_paying = true;
        ShowText(_paymentsError, null);
        box.Enabled = false;
        save.Visibility = ViewStates.Invisible;
        saving.Visibility = ViewStates.Visible;
        HideKeyboard(box);

        var amountText = box.Text;
        PayResult result;
        try
        {
            result = await Task.Run(
                () => AppConfig.Get(Application.Context).Payments.PayAsync(sheetName, payment, amountText, CancellationToken.None));
        }
        catch (Exception)
        {
            // Something unexpected. It is not known whether anything was written, so say exactly that.
            result = new PayResult(PayStatus.Unknown, payment.Name);
        }

        s_paying = false;
        var message = PaymentMessages.For(result);

        if (IsFinishing || IsDestroyed)
        {
            // The screen was closed while saving. The outcome must still reach the user.
            Toast.MakeText(ApplicationContext, message, ToastLength.Long)?.Show();
            return;
        }

        saving.Visibility = ViewStates.Gone;
        if (result.Status == PayStatus.Saved)
        {
            Toast.MakeText(ApplicationContext, message, ToastLength.Short)?.Show();
            // The typed text must not come back when the list is drawn again.
            box.Text = string.Empty;
        }
        else
        {
            ShowText(_paymentsError, message);
            box.Enabled = true;
            save.Visibility = ViewStates.Visible;
        }

        if (result.Status != PayStatus.InvalidAmount)
        {
            await RefreshAsync();
        }
    }

    private void OnPaidHeaderClicked(object? sender, EventArgs e)
    {
        _paidExpanded = !_paidExpanded;
        ShowPaidList();
    }

    private void ShowPaidList()
    {
        _paidList.Visibility = _paidExpanded ? ViewStates.Visible : ViewStates.Gone;
        _paidChevron.Rotation = _paidExpanded ? 180f : 0f;
    }

    private void AddDividerIfNeeded(LinearLayout list)
    {
        if (list.ChildCount == 0)
        {
            return;
        }

        var density = Resources?.DisplayMetrics?.Density ?? 1f;
        var divider = new View(this);
        divider.SetBackgroundColor(new AndroidColor(GetColor(Resource.Color.divider)));
        var size = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, (int)density))
        {
            MarginStart = (int)(20 * density),
            MarginEnd = (int)(20 * density),
        };
        list.AddView(divider, size);
    }

    private void HideKeyboard(View view)
    {
        view.ClearFocus();
        var keyboard = (InputMethodManager?)GetSystemService(InputMethodService);
        keyboard?.HideSoftInputFromWindow(view.WindowToken, HideSoftInputFlags.None);
    }

    // ---- Spends kept on the phone ----

    private void OnPendingChanged(object? sender, EventArgs e) => RunOnUiThread(RenderPending);

    /// <summary>Asks for a send when some entry can go. Entries that need the user are not sent by this.</summary>
    private void SendPendingIfAny()
    {
        try
        {
            if (PendingSpends.Queue(this).HasWorkToSend)
            {
                PendingSpends.SendSoon(this);
            }
        }
        catch (Exception)
        {
            // The entries stay on the phone; the next spend or visit asks again.
        }
    }

    private void RenderPending()
    {
        if (IsDestroyed)
        {
            return;
        }

        IReadOnlyList<PendingSpend> entries;
        try
        {
            entries = PendingSpends.Queue(this).Entries;
        }
        catch (Exception)
        {
            entries = [];
        }

        _pendingList.RemoveAllViews();
        _pendingGroup.Visibility = entries.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        _pendingCount.Text = entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var entry in entries)
        {
            AddDividerIfNeeded(_pendingList);
            var row = LayoutInflater.Inflate(Resource.Layout.item_pending, _pendingList, false)!;
            row.FindViewById<TextView>(Resource.Id.pending_line)!.Text = QueueMessages.Line(entry);
            var state = row.FindViewById<TextView>(Resource.Id.pending_state)!;
            state.Text = QueueMessages.State(entry);
            state.SetTextColor(new AndroidColor(GetColor(entry.NeedsAttention ? Resource.Color.text_error : Resource.Color.text_secondary)));
            row.Click += (_, _) => OnPendingClicked(entry);
            _pendingList.AddView(row);
        }
    }

    private void OnPendingClicked(PendingSpend entry)
    {
        if (entry.State == PendingState.Sending)
        {
            return;
        }

        var dialog = new AlertDialog.Builder(this)
            .SetTitle(QueueMessages.Line(entry))!
            .SetMessage(QueueMessages.Explain(entry))!
            .SetNegativeButton(QueueMessages.Keep, (_, _) => { })!
            .SetNeutralButton(QueueMessages.Remove, (_, _) => ConfirmRemove(entry))!;
        if (entry.NeedsAttention)
        {
            var again = entry.State == PendingState.Unclear ? QueueMessages.SendAgain : QueueMessages.TryAgain;
            dialog.SetPositiveButton(again, (_, _) =>
            {
                PendingSpends.Queue(this).SendAgain(entry.Id);
                SendPendingIfAny();
            });
        }

        dialog.Show();
    }

    private void ConfirmRemove(PendingSpend entry)
    {
        new AlertDialog.Builder(this)
            .SetTitle(QueueMessages.Remove + "?")!
            .SetMessage(QueueMessages.ConfirmRemove(entry))!
            .SetPositiveButton(QueueMessages.Remove, (_, _) =>
            {
                if (!PendingSpends.Queue(this).Remove(entry.Id))
                {
                    ShowStatus(QueueMessages.StillSending, isError: true);
                }
            })!
            .SetNegativeButton(QueueMessages.Keep, (_, _) => { })!
            .Show();
    }

    // ---- Opening the sheet ----

    private async void OnMonthCardClicked(object? sender, EventArgs e)
    {
        string link;
        try
        {
            var sheetId = _overview?.Find(ShownMonth)?.SheetId;
            var spreadsheetId = await Task.Run(() => AppConfig.Get(Application.Context).SpreadsheetId);
            link = SheetLink.For(spreadsheetId, sheetId);
        }
        catch (Exception)
        {
            ShowStatus(MonthMessages.NoSheetsApp, isError: true);
            return;
        }

        var address = AndroidUri.Parse(link);
        try
        {
            StartActivity(new Intent(Intent.ActionView, address).SetPackage(SheetsPackage));
        }
        catch (ActivityNotFoundException)
        {
            // Google Sheets is not on the phone. Any app that can show the address will do.
            try
            {
                StartActivity(new Intent(Intent.ActionView, address));
            }
            catch (ActivityNotFoundException)
            {
                ShowStatus(MonthMessages.NoSheetsApp, isError: true);
            }
        }
    }

    // ---- Creating the next month's sheet ----

    private void OnCreateNextClicked(object? sender, EventArgs e)
    {
        if (s_creating || _overview is not { NextSheetName: { } nextName, LatestSheetName: { } latestName })
        {
            return;
        }

        new AlertDialog.Builder(this)
            .SetTitle(MonthMessages.CreateButton(nextName) + "?")!
            .SetMessage(MonthMessages.ConfirmCreate(nextName, latestName))!
            .SetPositiveButton(Resource.String.create_confirm, async (_, _) => await CreateNextAsync(nextName))!
            .SetNegativeButton(Resource.String.create_cancel, (_, _) => { })!
            .Show();
    }

    private async Task CreateNextAsync(string nextName)
    {
        if (s_creating)
        {
            return;
        }

        s_creating = true;
        ShowStatus(null, isError: false);
        Render();

        CreateMonthResult result;
        try
        {
            result = await Task.Run(
                () => AppConfig.Get(Application.Context).Months.CreateNextAsync(nextName, CancellationToken.None));
        }
        catch (Exception)
        {
            // Something unexpected. It is not known whether the sheet was created, so say exactly that.
            result = new CreateMonthResult(CreateMonthStatus.Unknown, nextName);
        }

        s_creating = false;
        var message = MonthMessages.For(result);

        if (IsFinishing || IsDestroyed)
        {
            // The screen was closed while creating. The outcome must still reach the user.
            Toast.MakeText(ApplicationContext, message, ToastLength.Long)?.Show();
            return;
        }

        ShowStatus(message, isError: result.Status != CreateMonthStatus.Created);
        if (result.Status == CreateMonthStatus.Created)
        {
            // Spends waiting for this sheet can go now.
            SendPendingIfAny();
        }

        Render();
        await RefreshAsync();
    }

    private void ShowStatus(string? message, bool isError)
    {
        _status.SetTextColor(new AndroidColor(GetColor(isError ? Resource.Color.text_error : Resource.Color.text_secondary)));
        ShowText(_status, message);
    }

    private static void ShowText(TextView view, string? message)
    {
        view.Text = message ?? string.Empty;
        view.Visibility = string.IsNullOrEmpty(message) ? ViewStates.Gone : ViewStates.Visible;
    }

    /// <summary>Ties a row of the list to its payment.</summary>
    private sealed class PaymentTag(RegularPayment payment) : Java.Lang.Object
    {
        public RegularPayment Payment { get; } = payment;
    }
}
