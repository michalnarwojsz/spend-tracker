using Android.Content;
using Android.Content.Res;
using Android.Views;
using Android.Widget;
using SpendTracker.Core;

namespace SpendTracker.Android;

/// <summary>How a category looks in the pop-up: its icon, its colors and its short name.</summary>
internal static class CategoryLook
{
    public static int Icon(SpendCategory category) => category.AmountColumn switch
    {
        SheetLayout.Daily => Resource.Drawable.ic_cat_daily,
        SheetLayout.Fuel => Resource.Drawable.ic_cat_fuel,
        SheetLayout.School => Resource.Drawable.ic_cat_school,
        SheetLayout.Chess => Resource.Drawable.ic_cat_chess,
        _ => Resource.Drawable.ic_cat_other,
    };

    /// <summary>The short name, shown only in the category picker and read out by the screen reader.</summary>
    public static string ShortName(SpendCategory category) => category.AmountColumn switch
    {
        SheetLayout.Daily => "Na życie",
        SheetLayout.Fuel => "Paliwo",
        SheetLayout.School => "Szkoła",
        SheetLayout.Chess => "Szachy",
        _ => "Ekstra",
    };

    private static (int Background, int Foreground) Colors(SpendCategory category) => category.AmountColumn switch
    {
        SheetLayout.Daily => (Resource.Color.cat_daily_bg, Resource.Color.cat_daily_fg),
        SheetLayout.Fuel => (Resource.Color.cat_fuel_bg, Resource.Color.cat_fuel_fg),
        SheetLayout.School => (Resource.Color.cat_school_bg, Resource.Color.cat_school_fg),
        SheetLayout.Chess => (Resource.Color.cat_chess_bg, Resource.Color.cat_chess_fg),
        _ => (Resource.Color.cat_other_bg, Resource.Color.cat_other_fg),
    };

    /// <summary>Puts the category's icon, in its colors, on a round image view.</summary>
    public static void Apply(Context context, ImageView view, SpendCategory category)
    {
        var (background, foreground) = Colors(category);
        view.SetImageResource(Icon(category));
        view.BackgroundTintList = ColorStateList.ValueOf(new global::Android.Graphics.Color(context.GetColor(background)));
        view.ImageTintList = ColorStateList.ValueOf(new global::Android.Graphics.Color(context.GetColor(foreground)));
        view.ContentDescription = ShortName(category);
    }

    /// <summary>
    /// Shows the five categories as round icons, each with its short name, next to <paramref name="anchor"/>.
    /// The chosen one is handed to <paramref name="picked"/>.
    /// </summary>
    public static void ShowPicker(Context context, View anchor, SpendCategory current, Action<SpendCategory> picked)
    {
        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        int Dp(float value) => (int)(value * density);

        var row = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetBackgroundResource(Resource.Drawable.picker_background);
        row.SetPadding(Dp(8), Dp(10), Dp(8), Dp(8));
        var popup = new PopupWindow(row, ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, true)
        {
            Elevation = Dp(8),
        };

        foreach (var category in SpendCategory.All)
        {
            var item = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical, Clickable = true, Focusable = true };
            item.SetGravity(GravityFlags.CenterHorizontal);
            item.SetPadding(Dp(6), Dp(2), Dp(6), Dp(2));
            item.ContentDescription = ShortName(category);

            var icon = new ImageView(context);
            icon.SetBackgroundResource(Resource.Drawable.circle);
            icon.SetPadding(Dp(11), Dp(11), Dp(11), Dp(11));
            Apply(context, icon, category);
            icon.ImportantForAccessibility = ImportantForAccessibility.No;
            if (category == current)
            {
                // The chosen one is shown in the app's own color.
                icon.BackgroundTintList = ColorStateList.ValueOf(new global::Android.Graphics.Color(context.GetColor(Resource.Color.brand)));
                icon.ImageTintList = ColorStateList.ValueOf(new global::Android.Graphics.Color(context.GetColor(Resource.Color.on_brand)));
            }

            item.AddView(icon, new LinearLayout.LayoutParams(Dp(46), Dp(46)));

            var name = new TextView(context) { Text = ShortName(category), TextSize = 11 };
            name.SetTextColor(new global::Android.Graphics.Color(context.GetColor(Resource.Color.text_secondary)));
            name.ImportantForAccessibility = ImportantForAccessibility.No;
            var nameLayout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = Dp(4),
                Gravity = GravityFlags.CenterHorizontal,
            };
            item.AddView(name, nameLayout);

            item.Click += (_, _) =>
            {
                popup.Dismiss();
                picked(category);
            };
            row.AddView(item);
        }

        popup.ShowAsDropDown(anchor, 0, Dp(6));
    }
}
