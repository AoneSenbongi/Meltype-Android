// SPDX-License-Identifier: GPL-3.0-or-later
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Meltype.AndroidCore;

namespace Meltype.Mobile;

internal sealed class ShiftStateDrawable(int size, Color color) : Drawable
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias) { Color = color, StrokeWidth = 1.6f, StrokeJoin = Paint.Join.Round };
    private bool _active, _locked;
    internal void Show(bool active, bool locked)
    {
        if (_active == active && _locked == locked) return;
        _active = active; _locked = locked; InvalidateSelf();
    }
    public override void Draw(Canvas canvas)
    {
        var checkpoint = canvas.Save();
        canvas.Translate(Bounds.ExactCenterX() - size / 2f, Bounds.ExactCenterY() - size / 2f);
        canvas.Scale(size / 24f, size / 24f);
        using var arrow = new global::Android.Graphics.Path();
        arrow.MoveTo(12, 2); arrow.LineTo(22, 12); arrow.LineTo(17, 12);
        arrow.LineTo(17, 19); arrow.LineTo(7, 19); arrow.LineTo(7, 12); arrow.LineTo(2, 12); arrow.Close();
        _paint.SetStyle(_active ? Paint.Style.Fill! : Paint.Style.Stroke!);
        canvas.DrawPath(arrow, _paint);
        if (_locked)
        {
            _paint.SetStyle(Paint.Style.Fill!);
            canvas.DrawRect(7, 21, 17, 23, _paint);
        }
        canvas.RestoreToCount(checkpoint);
    }
    public override void SetAlpha(int alpha) { _paint.Alpha = alpha; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? colorFilter) { _paint.SetColorFilter(colorFilter); InvalidateSelf(); }
    public override int Opacity => -3;
}

internal sealed class GodanDirectionDrawable : Drawable
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias) { Color = Color.Rgb(128, 203, 196) };
    private GodanDirection? _direction;
    internal void Show(GodanDirection? direction) { _direction = direction; InvalidateSelf(); }
    public override void Draw(Canvas canvas)
    {
        if (_direction is null or GodanDirection.Tap) return;
        var b = Bounds;
        using var path = new global::Android.Graphics.Path();
        path.MoveTo(b.ExactCenterX(), b.ExactCenterY());
        switch (_direction)
        {
            case GodanDirection.Left: path.LineTo(b.Left, b.Top); path.LineTo(b.Left, b.Bottom); break;
            case GodanDirection.Right: path.LineTo(b.Right, b.Top); path.LineTo(b.Right, b.Bottom); break;
            case GodanDirection.Up: path.LineTo(b.Left, b.Top); path.LineTo(b.Right, b.Top); break;
            case GodanDirection.Down: path.LineTo(b.Left, b.Bottom); path.LineTo(b.Right, b.Bottom); break;
        }
        path.Close(); canvas.DrawPath(path, _paint);
    }
    public override void SetAlpha(int alpha) { _paint.Alpha = alpha; InvalidateSelf(); }
    public override void SetColorFilter(ColorFilter? colorFilter) { _paint.SetColorFilter(colorFilter); InvalidateSelf(); }
    public override int Opacity => -3;
}

internal sealed class GodanPopup(Context context)
{
    private PopupWindow? _popup;
    private GodanDirection? _shownDirection;
    private GodanKey? _shownKey;
    private int Dp(float value) => MobileStyle.Dp(context, value);

    internal void Show(GodanKey key, View anchor, GodanDirection? direction = null)
    {
        if (_popup != null && _shownKey == key && _shownDirection == direction) return;
        Hide();
        var selected = direction is not null and not GodanDirection.Tap;
        var action = key.Action(direction ?? GodanDirection.Tap);
        if (action == null) return;
        var content = new FrameLayout(context) { ContentDescription = selected ? "GODANフリック " + action.Label : "GODANフリック候補" };
        var background = new GradientDrawable();
        background.SetColor(Color.Rgb(60, 71, 76)); background.SetCornerRadius(Dp(4));
        content.Background = background;
        void Label(string text, float size, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            var label = new TextView(context) { Text = text, TextSize = size, Gravity = GravityFlags.Center,
                Clickable = false, Focusable = false };
            label.SetTextSize(global::Android.Util.ComplexUnitType.Dip, size);
            label.SetTextColor(Color.White); label.SetIncludeFontPadding(false); label.SetSingleLine(true);
            content.AddView(label, new FrameLayout.LayoutParams(-2, -2, GravityFlags.Center)
            { LeftMargin = Dp(left), TopMargin = Dp(top), RightMargin = Dp(right), BottomMargin = Dp(bottom) });
        }
        if (selected) Label(action.Label, action.Label.Length > 1 ? 26 : 31);
        else
        {
            Label(key.Label, key.Label.Length > 1 ? 13 : 24);
            // Gboard omits the hidden small-kana vowel actions from the initial popup.
            if (key.Left is { } left && left.Hint) Label(left.Label, 13, right: 20.5f);
            if (key.Up is { } up && (up.Hint || key.Label == "N")) Label(up.Label, 13, bottom: 20.5f);
            if (key.Right is { } right && right.Hint) Label(right.Label, 13, left: 20.5f);
            if (key.Down is { } down && down.Hint) Label(down.Label, 13, top: 20.5f);
        }
        var popup = new PopupWindow(content, Dp(56), Dp(56), false)
        { Focusable = false, OutsideTouchable = false, Touchable = false, Elevation = Dp(4) };
        popup.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        // DropDown offsets start at the key's bottom: subtract the key height as well.
        popup.ShowAsDropDown(anchor, (anchor.Width - Dp(56)) / 2, -Dp(56) - anchor.Height - Dp(16));
        _popup = popup; _shownKey = key; _shownDirection = direction;
    }

    internal void Hide()
    {
        _popup?.Dismiss(); _popup?.Dispose(); _popup = null; _shownKey = null; _shownDirection = null;
    }
}
