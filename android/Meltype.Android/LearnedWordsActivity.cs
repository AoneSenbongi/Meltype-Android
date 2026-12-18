// SPDX-License-Identifier: GPL-3.0-or-later
using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Meltype.AndroidCore;
using Meltype.Ime;

namespace Meltype.Mobile;

[Activity(Name = "jp.aonesenbongi.meltype.LearnedWordsActivity", Label = "学習した語", Exported = false)]
public sealed class LearnedWordsActivity : Activity
{
    private sealed record Entry(string Word, string Details, Action<LearningData> Forget);
    private static readonly string[] Categories = ["英語・日本語の判定", "選び直した変換", "予測語句", "文節の区切り", "ローマ字の訂正"];
    private LearningData? _data;
    private Entry[][] _entries = [[], [], [], [], []];
    private Entry[] _shown = [];
    private Spinner _category = null!;
    private EditText _search = null!;
    private TextView _status = null!;
    private ListView _list = null!;
    private Button _forgetRecent = null!;
    private bool _busy;

    protected override void AttachBaseContext(Context? context) =>
        base.AttachBaseContext(MobileStyle.ActivityContext(context!));

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        MobileStyle.Apply(this);
        Window!.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateAlwaysHidden);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35))
            Window.SetDecorFitsSystemWindows(false);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical, FocusableInTouchMode = true };
        var padding = MobileStyle.Dp(this, 20);
        layout.SetPadding(padding, padding, padding, padding);
        layout.SetBackgroundColor(MobileStyle.PageBackground);
        var title = new TextView(this) { Text = "学習した語", TextSize = 22 };
        title.SetTextColor(MobileStyle.Ink);
        layout.AddView(title);

        _category = new Spinner(this) { ContentDescription = "学習の種類" };
        var categories = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerItem, Categories);
        categories.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        _category.Adapter = categories;
        _category.ItemSelected += (_, _) => Render();
        layout.AddView(_category, new LinearLayout.LayoutParams(-1, MobileStyle.Dp(this, 48)));

        _search = new EditText(this) { Hint = "語句・読みで絞り込む", TextSize = 16,
            InputType = InputTypes.ClassText, ImeOptions = (ImeAction)0x1000000 };
        _search.SetSingleLine(true);
        _search.SetTextColor(MobileStyle.Ink);
        _search.TextChanged += (_, _) => Render();
        layout.AddView(_search);
        _status = new TextView(this) { TextSize = 13 };
        _status.SetTextColor(MobileStyle.Muted);
        layout.AddView(_status);
        _list = new ListView(this);
        _list.ItemClick += (_, e) =>
        {
            if (!_busy && e.Position >= 0 && e.Position < _shown.Length) ConfirmForget(_shown[e.Position]);
        };
        layout.AddView(_list, new LinearLayout.LayoutParams(-1, 0, 1));

        _forgetRecent = new Button(this) { Text = "直近1時間の学習を消す" };
        MobileStyle.Button(_forgetRecent);
        _forgetRecent.Click += (_, _) => ConfirmRecent();
        layout.AddView(_forgetRecent, new LinearLayout.LayoutParams(-1, MobileStyle.Dp(this, 48)));
        var frame = new FrameLayout(this);
        frame.AddView(layout, new FrameLayout.LayoutParams(-1, -1));
        frame.SetOnApplyWindowInsetsListener(new MainActivity.SetupInsets(MobileStyle.Dp(this, 12), () => { }));
        SetContentView(frame);
        frame.RequestApplyInsets();
        layout.RequestFocus();
        _ = Reload();
    }

    private async Task Reload(Func<LearningData, string?>? change = null)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = "読み込み中…";
        _list.Enabled = _forgetRecent.Enabled = false;
        var directory = FilesDir!.AbsolutePath;
        try
        {
            var (entries, message) = await Task.Run(() =>
            {
                if (_data is null)
                {
                    AndroidLearningMigration.ImportLegacy(directory);
                    _data = LearningData.OpenStandalone(directory);
                }
                var message = change?.Invoke(_data);
                Entry[][] entries =
                [
                    _data.Languages().Select(word => new Entry(word.Word,
                        $"{(word.English ? "英語" : "日本語")} · {word.Count}回" +
                        (word.Context is { } context ? " · " + context : "") +
                        (word.Active ? "" : " · 学習待ち"),
                        data => data.ForgetLanguages([word.EntryKey]))).ToArray(),
                    _data.Conversions().Select(word => new Entry(word.Text, word.Reading,
                        data => data.ForgetConversion(word.Reading))).ToArray(),
                    _data.Predictions().Select(word => new Entry(word.Text, word.Reading,
                        data => { data.ForgetPrediction(word.Reading, word.Text); })).ToArray(),
                    _data.ClauseBoundaries().Select(word => new Entry(word.Text.Replace(" ", "｜"), word.Reading,
                        data => data.ForgetBoundary(word.Reading))).ToArray(),
                    _data.SpellingCorrections().Select(word => new Entry(word.Text, word.Reading,
                        data => data.ForgetCorrection(word.Reading))).ToArray(),
                ];
                return (entries, message);
            });
            if (IsDestroyed || IsFinishing) return;
            _entries = entries;
            _list.Enabled = _forgetRecent.Enabled = true;
            if (message is not null) Toast.MakeText(this, message, ToastLength.Short)!.Show();
            _busy = false;
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            if (!IsDestroyed && !IsFinishing) _status.Text = "学習データを読み込めませんでした。";
        }
        finally { _busy = false; }
    }

    private void Render()
    {
        if (_busy || _list is null) return;
        var filter = _search.Text?.Trim() ?? "";
        _shown = _entries[Math.Clamp(_category.SelectedItemPosition, 0, Categories.Length - 1)]
            .Where(entry => entry.Word.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                entry.Details.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        _status.Text = _shown.Length == 0 ? "該当する語句はありません" : $"{_shown.Length}件";
        _list.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleListItem1,
            _shown.Select(entry => $"{entry.Word}\n{entry.Details}").ToArray());
    }

    private void ConfirmForget(Entry entry)
    {
        using var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("この学習を消しますか？");
        dialog.SetMessage(entry.Word);
        dialog.SetNegativeButton("キャンセル", (_, _) => { });
        dialog.SetPositiveButton("消す", (_, _) => _ = Reload(data => { entry.Forget(data); return "学習を消しました"; }));
        dialog.Show();
    }

    private void ConfirmRecent()
    {
        using var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("直近1時間の学習を消しますか？");
        dialog.SetMessage("Coreが学習した判定・変換・予測語句が対象です。");
        dialog.SetNegativeButton("キャンセル", (_, _) => { });
        dialog.SetPositiveButton("消す", (_, _) => _ = Reload(data =>
            $"{data.ForgetSince(DateTime.UtcNow.AddHours(-1))}件の学習を消しました"));
        dialog.Show();
    }
}
