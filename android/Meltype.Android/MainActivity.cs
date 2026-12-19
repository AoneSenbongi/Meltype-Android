// SPDX-License-Identifier: GPL-3.0-or-later
using Android.App;
using Android.Content;
using Android.Graphics;
using Path = System.IO.Path;
using Resource = Meltype.Android.Resource;
using Android.OS;
using Android.Provider;
using Settings = Android.Provider.Settings;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using System.Text;

namespace Meltype.Mobile;

[Activity(Name = "jp.aonesenbongi.meltype.MainActivity", Label = "Meltype", MainLauncher = true, Exported = true)]
public sealed class MainActivity : Activity
{
    private TextView? _setupStatus;
    private Action? _refreshPreferences;
    private ISharedPreferences? _layoutPreferences;
    private ISharedPreferencesOnSharedPreferenceChangeListener? _layoutListener;
    private TextView? _dictionaryStatus;
    private Switch? _updateNotifications;
    private bool _refreshingNotifications;
    private bool _notificationsWereBlocked;
    private string DictionaryPath => Path.Combine(FilesDir!.AbsolutePath, "user-dictionary.json");
    private int Dp(float value) => MobileStyle.Dp(this, value);
    protected override void AttachBaseContext(Context? context) =>
        base.AttachBaseContext(MobileStyle.ActivityContext(context!));
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        MobileStyle.Apply(this);
        Window!.SetSoftInputMode(SoftInput.AdjustResize);
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35)) Window.SetDecorFitsSystemWindows(false);
        var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        layout.SetPadding(Dp(20), Dp(16), Dp(20), Dp(20));
        layout.SetBackgroundColor(MobileStyle.PageBackground);
        var header = new LinearLayout(this); header.SetGravity(GravityFlags.CenterVertical);
        var mark = new ImageView(this); mark.SetImageResource(Resource.Drawable.ic_meltype_mark);
        mark.ContentDescription = "Meltypeのアイコン";
        header.AddView(mark, new LinearLayout.LayoutParams(Dp(28), Dp(28)) { RightMargin = Dp(8) });
        header.AddView(Label("Meltype · Android", 22, MobileStyle.Ink)); layout.AddView(header);
        _setupStatus = Label("設定を確認しています…", 13, MobileStyle.Muted);
        _setupStatus.SetPadding(0, Dp(12), 0, Dp(12)); layout.AddView(_setupStatus);
        Button Add(string text, Action action, LinearLayout? parent = null)
        {
            var button = new Button(this) { Text = text, TextSize = 14 };
            MobileStyle.Button(button);
            button.Click += (_, _) => action();
            (parent ?? layout).AddView(button, parent == null || parent.Orientation == Orientation.Vertical
                ? new LinearLayout.LayoutParams(-1, Dp(48)) { TopMargin = Dp(8) }
                : new LinearLayout.LayoutParams(0, Dp(48), 1) { LeftMargin = Dp(2), RightMargin = Dp(2) });
            return button;
        }
        LinearLayout Section(string title)
        {
            var group = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var heading = Label(title, 16, MobileStyle.Ink);
            heading.SetPadding(0, Dp(20), 0, Dp(6));
            group.AddView(heading);
            layout.AddView(group);
            return group;
        }

        var setup = new LinearLayout(this) { BaselineAligned = false }; layout.AddView(setup);
        Add("有効にする", () => StartActivity(new Intent(Settings.ActionInputMethodSettings)), setup);
        Add("キーボードを選ぶ", () => ((InputMethodManager)GetSystemService(InputMethodService)!).ShowInputMethodPicker(), setup);
        var keyboardSettings = Section("キーボード");
        var candidateSettings = Section("変換候補");
        var inputSettings = Section("入力操作");
        var symbolSettings = Section("記号・空白");
        var learningSettings = Section("辞書・学習");
        var aiSettings = Section("端末内AI");

        var layoutPreferences = GetSharedPreferences("keyboard-layout", FileCreationMode.Private)!;
        _layoutPreferences = layoutPreferences;
        var layoutRow = new LinearLayout(this); layoutRow.SetGravity(GravityFlags.CenterVertical);
        layoutRow.AddView(Label("キーボード配列", 14, MobileStyle.Ink), new LinearLayout.LayoutParams(0,-2,1));
        var layoutChoice = new Spinner(this) { ContentDescription = "キーボード配列" };
        var layoutAdapter = new ArrayAdapter<string>(this,global::Android.Resource.Layout.SimpleSpinnerItem,new[]{"QWERTY","GODAN","かなフリック"});
        layoutAdapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        layoutChoice.Adapter = layoutAdapter;
        int ReadLayout()
        {
            var mode = layoutPreferences.GetInt("layout-mode", 0);
            return mode is 1 or 2 ? mode : 0;
        }
        var selectedLayout = ReadLayout();
        layoutChoice.SetSelection(selectedLayout);
        layoutChoice.ItemSelected += (_,e) =>
        {
            if(e.Position==selectedLayout)return;
            if(layoutPreferences.Edit()!.PutInt("layout-mode",e.Position)!.Commit())
            { selectedLayout=e.Position; Recreate(); }
            else Toast.MakeText(this,"配列を保存できません。",ToastLength.Short)!.Show();
        };
        layoutRow.AddView(layoutChoice,new LinearLayout.LayoutParams(-2,Dp(48)));keyboardSettings.AddView(layoutRow);
        var englishRow = new LinearLayout(this); englishRow.SetGravity(GravityFlags.CenterVertical);
        englishRow.AddView(Label("英字入力（カナ12）", 14, MobileStyle.Ink), new LinearLayout.LayoutParams(0,-2,1));
        var englishChoice = new Spinner(this) { ContentDescription = "英字入力" };
        var englishAdapter = new ArrayAdapter<string>(this,global::Android.Resource.Layout.SimpleSpinnerItem,new[]{"フリック","QWERTY"});
        englishAdapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        englishChoice.Adapter = englishAdapter;
        var selectedEnglish = layoutPreferences.GetBoolean("kana12-english-qwerty", false) ? 1 : 0;
        englishChoice.SetSelection(selectedEnglish);
        englishChoice.ItemSelected += (_,e) =>
        {
            if(e.Position==selectedEnglish)return;
            if(layoutPreferences.Edit()!.PutBoolean("kana12-english-qwerty",e.Position==1)!.Commit()) selectedEnglish=e.Position;
            else Toast.MakeText(this,"英字入力の設定を保存できません。",ToastLength.Short)!.Show();
        };
        englishRow.AddView(englishChoice,new LinearLayout.LayoutParams(-2,Dp(48)));keyboardSettings.AddView(englishRow);
        var numbersRow = new LinearLayout(this); numbersRow.SetGravity(GravityFlags.CenterVertical);
        numbersRow.AddView(Label("英語の数字入力（カナ12）", 14, MobileStyle.Ink), new LinearLayout.LayoutParams(0,-2,1));
        var numbersChoice = new Spinner(this) { ContentDescription = "英語の数字入力" };
        var numbersAdapter = new ArrayAdapter<string>(this,global::Android.Resource.Layout.SimpleSpinnerItem,new[]{"テンキー","QWERTY記号面"});
        numbersAdapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        numbersChoice.Adapter = numbersAdapter;
        var selectedNumbers = layoutPreferences.GetBoolean("kana12-english-tenkey", true) ? 0 : 1;
        numbersChoice.SetSelection(selectedNumbers);
        numbersChoice.ItemSelected += (_,e) =>
        {
            if(e.Position==selectedNumbers)return;
            if(layoutPreferences.Edit()!.PutBoolean("kana12-english-tenkey",e.Position==0)!.Commit()) selectedNumbers=e.Position;
            else Toast.MakeText(this,"英語の数字入力の設定を保存できません。",ToastLength.Short)!.Show();
        };
        numbersRow.AddView(numbersChoice,new LinearLayout.LayoutParams(-2,Dp(48)));keyboardSettings.AddView(numbersRow);
        var holdRow = new LinearLayout(this); holdRow.SetGravity(GravityFlags.CenterVertical);
        holdRow.AddView(Label("QWERTYの長押し", 14, MobileStyle.Ink), new LinearLayout.LayoutParams(0,-2,1));
        var holdChoice = new Spinner(this) { ContentDescription = "QWERTYの長押し" };
        var holdAdapter = new ArrayAdapter<string>(this,global::Android.Resource.Layout.SimpleSpinnerItem,new[]{"記号","連続入力"});
        holdAdapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        holdChoice.Adapter = holdAdapter;
        var selectedHold = layoutPreferences.GetBoolean("repeat-characters", false) ? 1 : 0;
        holdChoice.SetSelection(selectedHold);
        holdChoice.ItemSelected += (_,e) =>
        {
            if(e.Position==selectedHold)return;
            if(layoutPreferences.Edit()!.PutBoolean("repeat-characters",e.Position==1)!.Commit()) selectedHold=e.Position;
            else Toast.MakeText(this,"QWERTYの長押しの設定を保存できません。",ToastLength.Short)!.Show();
        };
        holdRow.AddView(holdChoice,new LinearLayout.LayoutParams(-2,Dp(48)));keyboardSettings.AddView(holdRow);
        var themeRow = new LinearLayout(this);
        themeRow.SetGravity(GravityFlags.CenterVertical);
        themeRow.AddView(Label("テーマ", 14, MobileStyle.Ink), new LinearLayout.LayoutParams(0, -2, 1));
        var theme = new Spinner(this) { ContentDescription = "テーマ" };
        var themeAdapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerItem,
            new[] { "システムに合わせる", "ライト", "ダーク" });
        themeAdapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
        theme.Adapter = themeAdapter;
        var selectedTheme = MobileStyle.Theme(this);
        theme.SetSelection(Enum.IsDefined(selectedTheme) ? (int)selectedTheme : 0);
        theme.ItemSelected += (_, e) =>
        {
            var chosen = (KeyboardTheme)e.Position;
            if (chosen == MobileStyle.Theme(this)) return;
            if (MobileStyle.SaveTheme(this, chosen)) Recreate();
            else Toast.MakeText(this, "テーマを保存できません。", ToastLength.Long)!.Show();
        };
        themeRow.AddView(theme, new LinearLayout.LayoutParams(-2, Dp(48)));
        keyboardSettings.AddView(themeRow);
        _updateNotifications = new Switch(this) { Text = "更新通知", TextSize = 14, ContentDescription = "更新通知" };
        _updateNotifications.SetTextColor(MobileStyle.Ink);
        _updateNotifications.CheckedChange += (_, e) =>
        {
            if (_refreshingNotifications) return;
            if (e.IsChecked && OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != global::Android.Content.PM.Permission.Granted)
            {
                RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 77);
                return;
            }
            SetUpdateNotifications(e.IsChecked);
        };
        _updateNotifications.LongClick += (_, _) => StartActivity(new Intent(Settings.ActionAppNotificationSettings).PutExtra(Settings.ExtraAppPackage, PackageName));
        RefreshUpdateNotifications();
        UpdateNotifications.RefreshSubscription(this);
        Add("単語登録・辞書の取り込み", ShowDictionary, learningSettings);
        Add("辞書と学習データを書き出す", () => PickTransfer(true), learningSettings);
        Add("辞書と学習データを読み込む", () => PickTransfer(false), learningSettings);
        _dictionaryStatus = Label("", 12, MobileStyle.Muted);
        _dictionaryStatus.SetPadding(0, Dp(4), 0, Dp(12)); learningSettings.AddView(_dictionaryStatus); RefreshDictionary();
        var preferences = new InputPreferenceStore(Path.Combine(FilesDir!.AbsolutePath, "input-preferences.json"));
        var punctuation = new LinearLayout(this) { BaselineAligned = false };
        symbolSettings.AddView(punctuation);
        Spinner Choice(string title, string[] values)
        {
            var field = new LinearLayout(this) { Orientation = Orientation.Vertical };
            field.AddView(Label(title, 13, MobileStyle.Ink));
            var spinner = new Spinner(this);
            var adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerItem, values);
            adapter.SetDropDownViewResource(global::Android.Resource.Layout.SimpleSpinnerDropDownItem);
            spinner.Adapter = adapter;
            field.AddView(spinner, new LinearLayout.LayoutParams(-1, Dp(48)));
            punctuation.AddView(field, new LinearLayout.LayoutParams(0, -2, 1)); return spinner;
        }
        var commas = new[] { "、", "，", "," }; var periods = new[] { "。", "．", "." };
        var comma = Choice("読点", ["、（読点）", "，（全角）", ",（半角）"]);
        var period = Choice("句点", ["。（句点）", "．（全角）", ".（半角）"]);
        Add("句読点を保存", () =>
        {
            try
            {
                preferences.Save(preferences.Current with { Comma = commas[comma.SelectedItemPosition], Period = periods[period.SelectedItemPosition] });
                Toast.MakeText(this, "句読点を保存しました。次の入力から反映します。", ToastLength.Short)!.Show();
            }
            catch (IOException) { SaveError(); }
        }, symbolSettings);
        void SaveError() => Toast.MakeText(this, "設定を保存できません。空き容量を確認してください。", ToastLength.Long)!.Show();
        var learning = new Switch(this) { Text = "変換の学習", TextSize = 14 };
        learning.SetTextColor(MobileStyle.Ink);
        learningSettings.AddView(learning, new LinearLayout.LayoutParams(-1, Dp(56)) { TopMargin = Dp(8) });
        var learningStatus = Label("変換の学習と文脈別の学習はQWERTYで適用されます。", 12, MobileStyle.Muted); learningSettings.AddView(learningStatus);
        Add("学習した語", () => StartActivity(new Intent(this, typeof(LearnedWordsActivity))), learningSettings);
        var typedKeyLabels = new[] { "表示しない", "打ったキー", "漢字変換前の読み" };
        var typedKeys = new Button(this);
        MobileStyle.Button(typedKeys);
        candidateSettings.AddView(typedKeys);
        typedKeys.Click += (_, _) =>
        {
            var dialog = new AlertDialog.Builder(this)
                .SetTitle("候補欄に表示する入力")!
                .SetSingleChoiceItems(typedKeyLabels, (int)preferences.Current.EffectiveTypedKeys(), (sender, choice) =>
                {
                    var style = (TypedKeysStyle)choice.Which;
                    try { preferences.Save(preferences.Current with { TypedKeys = style, ShowTypedKeys = style != TypedKeysStyle.Off }); }
                    catch (IOException) { SaveError(); }
                    if (sender is IDialogInterface picker) picker.Dismiss();
                    typedKeys.Text = $"候補欄に表示する入力（{typedKeyLabels[(int)preferences.Current.EffectiveTypedKeys()]}）";
                })!;
            dialog.Show();
        };
        var featureSwitches = new List<(Switch Control, InputFeatureSetting Feature)>();
        var refreshing = false;
        void RefreshPreferences()
        {
            refreshing = true;
            try
            {
                var settings = preferences.Current;
                selectedLayout = ReadLayout();
                if (layoutChoice.SelectedItemPosition != selectedLayout) layoutChoice.SetSelection(selectedLayout);
                englishRow.Visibility = numbersRow.Visibility = selectedLayout == 2 ? ViewStates.Visible : ViewStates.Gone;
                selectedHold = layoutPreferences.GetBoolean("repeat-characters", false) ? 1 : 0;
                if (holdChoice.SelectedItemPosition != selectedHold) holdChoice.SetSelection(selectedHold);
                selectedEnglish = layoutPreferences.GetBoolean("kana12-english-qwerty", false) ? 1 : 0;
                if (englishChoice.SelectedItemPosition != selectedEnglish) englishChoice.SetSelection(selectedEnglish);
                selectedNumbers = layoutPreferences.GetBoolean("kana12-english-tenkey", true) ? 0 : 1;
                if (numbersChoice.SelectedItemPosition != selectedNumbers) numbersChoice.SetSelection(selectedNumbers);
                comma.SetSelection(Array.IndexOf(commas, settings.Comma));
                period.SetSelection(Array.IndexOf(periods, settings.Period));
                learning.Checked = settings.LearningEnabled;
                typedKeys.Text = $"候補欄に表示する入力（{typedKeyLabels[(int)settings.EffectiveTypedKeys()]}）";
                foreach (var (control, feature) in featureSwitches)
                {
                    control.Checked = feature.Read(settings);
                }
            }
            finally { refreshing = false; }
        }
        learning.CheckedChange += (_, e) =>
        {
            if (refreshing) return;
            try
            {
                preferences.Save(preferences.Current with { LearningEnabled = e.IsChecked });
            }
            catch (IOException) { SaveError(); }
            RefreshPreferences();
        };
        _refreshPreferences = RefreshPreferences;
        _layoutListener = new LayoutPreferenceListener(() => RunOnUiThread(RefreshPreferences));
        layoutPreferences.RegisterOnSharedPreferenceChangeListener(_layoutListener);
        var groups = new Dictionary<string, LinearLayout>
        {
            ["変換候補"] = candidateSettings,
            ["入力操作"] = inputSettings,
            ["記号・空白"] = symbolSettings,
            ["辞書・学習"] = learningSettings,
            ["端末内AI"] = aiSettings,
        };
        var nazunaAvailable = LocalZenz.NazunaAvailable(this);
        foreach (var feature in InputFeatureSettings.All.Where(f => f.Key != "EnterCommitsAsShown" &&
            (f.Key != "LocalZenz" || !nazunaAvailable)))
        {
            var control = new Switch(this) { Text = feature.Title, TextSize = 14, ContentDescription = "設定 " + feature.Key };
            control.SetTextColor(MobileStyle.Ink);
            featureSwitches.Add((control, feature));
            groups[feature.Section].AddView(control, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Dp(6), BottomMargin = Dp(6) });
            control.CheckedChange += (_,e) =>
            {
                if (refreshing) return;
                try { preferences.Save(feature.Write(preferences.Current, e.IsChecked)); }
                catch (IOException) { SaveError(); }
            };
        }
        if (nazunaAvailable)
        {
            string AiMode()
            {
                var current = preferences.Current;
                return current.LocalNazuna ? "Nazuna" : current.ZenzEnabled ? "Zenz" : "オフ";
            }
            var ai = new Button(this) { Text = "端末内AI（" + AiMode() + "）" };
            MobileStyle.Button(ai);
            aiSettings.AddView(ai);
            ai.Click += (_, _) =>
            {
                var choices = new[] { "オフ", "Zenz", "Nazuna" };
                new AlertDialog.Builder(this).SetTitle("端末内AI")!
                    .SetSingleChoiceItems(choices, Array.IndexOf(choices, AiMode()), (sender, selection) =>
                    {
                        try
                        {
                            preferences.Save(preferences.Current with
                            {
                                LocalZenz = selection.Which == 1, LocalNazuna = selection.Which == 2
                            });
                            ai.Text = "端末内AI（" + AiMode() + "）";
                        }
                        catch (IOException) { SaveError(); }
                        if (sender is IDialogInterface picker) picker.Dismiss();
                    })!.Show();
            };
            Add("Nazunaの候補変更ログ", () =>
            {
                var entries = NazunaChangeLog.Recent();
                var status = NazunaChangeLog.LatestRankingStatus() ??
                    "候補の採点記録はまだありません。Nazunaを選ぶと、文脈からの英日判定や空白キーでの変換時に採点します。";
                var changes = entries.Length == 0 ? "候補順の変更や誤字補正はまだありません。" : string.Join("\n\n", entries);
                new AlertDialog.Builder(this).SetTitle("Nazunaの候補変更ログ")!
                    .SetMessage(status + "\n\n" + changes)!
                    .SetPositiveButton("閉じる", (_, _) => { })!.Show();
            }, aiSettings);
        }
        RefreshPreferences();
        var trial = Label("試し書き", 16, MobileStyle.Ink); trial.SetPadding(0, Dp(24), 0, Dp(8)); layout.AddView(trial);
        var editor = new EditText(this) { Id = Resource.Id.test_editor, Hint = "kyouhagoogledekensaku", TextSize = 17, InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine, Gravity = GravityFlags.Top };
        editor.SetTextColor(MobileStyle.Ink); editor.SetHintTextColor(MobileStyle.Muted);
        editor.Background = MobileStyle.Outline(this);
        editor.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));
        layout.AddView(editor, new LinearLayout.LayoutParams(-1, Dp(120)));
        var tip = Label("空白キーで変換 · 確定キーで確定", 12, MobileStyle.Muted);
        tip.SetPadding(0, Dp(10), 0, Dp(6)); layout.AddView(tip);
        var appSettings = Section("アプリ情報");
        Add("アプリを更新", ShowUpdate, appSettings);
        appSettings.AddView(_updateNotifications, new LinearLayout.LayoutParams(-1, Dp(52)));
        Add("ライセンス", () =>
        {
            var text = ReadAsset("LICENSE.txt") + "\n\n" + ReadAsset("THIRD_PARTY_NOTICES.txt");
            var scroll = new ScrollView(this); scroll.AddView(new TextView(this) { Text = text, TextSize = 12 });
            var dialog = new AlertDialog.Builder(this);
            dialog.SetTitle("Meltype / Mozc / 同梱ライブラリ");
            dialog.SetView(scroll);
            dialog.SetPositiveButton("閉じる", (_, _) => { });
            dialog.Show();
        }, appSettings);
        var version = PackageManager?.GetPackageInfo(PackageName!, (global::Android.Content.PM.PackageInfoFlags)0)?.VersionName;
        var about = Label($"Android {version}\n雪代／Yukishiro氏のMeltypeを基にした非公式Forkです。変換にはOSS版Mozcを使用し、入力は端末内で処理します。", 12, MobileStyle.Muted);
        about.SetPadding(0, Dp(18), 0, 0); layout.AddView(about);
        var page = new ScrollView(this) { FillViewport = true }; page.AddView(layout);
        var frame = new FrameLayout(this); frame.AddView(page, new FrameLayout.LayoutParams(-1, -1));
        void ScrollEditor() { if (editor.HasFocus) page.Post(() => page.SmoothScrollTo(0, Math.Max(0, editor.Top - Dp(16)))); }
        editor.FocusChange += (_, e) => { if (e.HasFocus) page.PostDelayed(ScrollEditor, 200); };
        frame.SetOnApplyWindowInsetsListener(new SetupInsets(Dp(12), ScrollEditor));
        SetContentView(frame); frame.RequestApplyInsets();
        if (Intent?.GetBooleanExtra("selftest", false) == true) RunSelfTest(editor);
    }
    private void ShowUpdate() => StartActivity(new Intent(this, typeof(UpdateActivity)));
    internal sealed class SetupInsets(int gap, Action scroll) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? view, WindowInsets? insets)
        {
            if (view == null || insets == null) throw new ArgumentNullException();
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout())!;
                var keyboard = insets.GetInsets(WindowInsets.Type.Ime())!;
                view.SetPadding(bars.Left, bars.Top + gap, bars.Right, Math.Max(bars.Bottom, keyboard.Bottom) + gap);
            }
            else view.SetPadding(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop + gap, insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom + gap);
            view.Post(scroll); return insets;
        }
    }
    private void RefreshDictionary()
    {
        try { if (_dictionaryStatus != null) _dictionaryStatus.Text = $"ユーザー辞書 · {new AndroidUserDictionary(DictionaryPath).Count}件"; }
        catch (Exception ex) when (ex is IOException or DecoderFallbackException) { if (_dictionaryStatus != null) _dictionaryStatus.Text = "辞書を読めません。取り込み元を確認してください。"; }
    }
    private void ShowDictionary()
    {
        var fields = new LinearLayout(this) { Orientation = Orientation.Vertical }; fields.SetPadding(Dp(20), Dp(12), Dp(20), Dp(12));
        var reading = new EditText(this) { Hint = "読み（かな・英数字）", InputType = InputTypes.ClassText, ImeOptions = (ImeAction)0x1000000 };
        var word = new EditText(this) { Hint = "登録する単語・定型文", InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine, ImeOptions = (ImeAction)0x1000000 };
        reading.SetSingleLine(true); fields.AddView(reading); fields.AddView(word, new LinearLayout.LayoutParams(-1, Dp(96)));
        fields.AddView(Label("1文字の読みは候補のみ。既存の単語は保持します。", 12, MobileStyle.Muted));
        var register = new Button(this) { Text = "単語を登録" }; MobileStyle.Button(register); fields.AddView(register);
        var cancelEdit = new Button(this) { Text = "編集を取消" }; MobileStyle.Button(cancelEdit); cancelEdit.Visibility = ViewStates.Gone; fields.AddView(cancelEdit);
        var heading = Label("登録済みの単語", 14, MobileStyle.Ink); heading.SetPadding(0, Dp(16), 0, Dp(4)); fields.AddView(heading);
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var scroll = new ScrollView(this); scroll.AddView(list);
        fields.AddView(scroll, new LinearLayout.LayoutParams(-1, Dp(280)));
        UserWord? editing = null;
        void RefreshList()
        {
            list.RemoveAllViews();
            var words = new AndroidUserDictionary(DictionaryPath).Words;
            if (words.Count == 0)
            {
                list.AddView(Label("登録された単語はありません。", 13, MobileStyle.Muted));
                return;
            }
            foreach (var entry in words.Reverse())
            {
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal }; row.SetGravity(GravityFlags.CenterVertical);
                var text = new TextView(this) { Text = $"{entry.Reading} → {entry.Word}", TextSize = 15 };
                text.SetTextColor(MobileStyle.Ink);
                row.AddView(text, new LinearLayout.LayoutParams(0, -2, 1));
                var editButton = new Button(this) { Text = "編集" }; MobileStyle.Button(editButton);
                editButton.Click += (_, _) =>
                {
                    editing = entry; reading.Text = entry.Reading; word.Text = entry.Word;
                    register.Text = "変更を保存"; cancelEdit.Visibility = ViewStates.Visible;
                };
                row.AddView(editButton, new LinearLayout.LayoutParams(-2, Dp(44)));
                var deleteButton = new Button(this) { Text = "削除" }; MobileStyle.Button(deleteButton);
                deleteButton.Click += (_, _) =>
                {
                    var confirm = new AlertDialog.Builder(this);
                    confirm.SetTitle("単語を削除");
                    confirm.SetMessage($"「{entry.Word}」（読み：{entry.Reading}）を削除しますか？");
                    confirm.SetPositiveButton("削除", (_, _) =>
                    {
                        try
                        {
                            new AndroidUserDictionary(DictionaryPath).Remove(entry);
                            if (editing == entry) { editing = null; reading.Text = ""; word.Text = ""; register.Text = "単語を登録"; cancelEdit.Visibility = ViewStates.Gone; }
                            RefreshDictionary(); RefreshList();
                            Toast.MakeText(this, "削除しました。", ToastLength.Short)!.Show();
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.MakeText(this, "辞書を保存できません。空き容量を確認してください。", ToastLength.Long)!.Show(); }
                    });
                    confirm.SetNegativeButton("取消", (_, _) => { });
                    confirm.Show();
                };
                row.AddView(deleteButton, new LinearLayout.LayoutParams(-2, Dp(44)));
                list.AddView(row);
            }
        }
        cancelEdit.Click += (_, _) =>
        {
            editing = null; reading.Text = ""; word.Text = "";
            register.Text = "単語を登録"; cancelEdit.Visibility = ViewStates.Gone;
        };
        register.Click += (_, _) =>
        {
            try
            {
                var dictionary = new AndroidUserDictionary(DictionaryPath);
                if (editing is { } before)
                {
                    var updated = dictionary.Update(before, reading.Text ?? "", word.Text ?? "");
                    editing = null; register.Text = "単語を登録"; cancelEdit.Visibility = ViewStates.Gone;
                    reading.Text = ""; word.Text = "";
                    RefreshDictionary(); RefreshList();
                    Toast.MakeText(this, updated ? "変更しました。次の入力から反映します。" : "対象の単語が見つかりませんでした。", ToastLength.Short)!.Show();
                }
                else
                {
                    var added = dictionary.Add(reading.Text ?? "", word.Text ?? "");
                    RefreshDictionary(); RefreshList();
                    Toast.MakeText(this, added == 0 ? "同じ単語は登録済みです。" : "登録しました。次の入力から反映します。", ToastLength.Short)!.Show();
                    reading.Text = ""; word.Text = "";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast.MakeText(this, ex is InvalidDataException ? ex.Message : "辞書を保存できません。空き容量を確認してください。", ToastLength.Long)!.Show(); }
        };
        RefreshList();
        var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("ユーザー辞書"); dialog.SetView(fields);
        dialog.SetNeutralButton("ファイルを取り込む", (_, _) =>
        {
            var intent = new Intent(Intent.ActionOpenDocument); intent.SetType("*/*"); intent.AddCategory(Intent.CategoryOpenable);
            StartActivityForResult(intent, 501);
        });
        dialog.SetPositiveButton("閉じる", (_, _) => { }); dialog.Show();
    }
    private const int ExportData = 502, ImportData = 503;
    private bool _transferring;

    private void PickTransfer(bool export)
    {
        if (_transferring) return;
        var intent = new Intent(export ? Intent.ActionCreateDocument : Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(export ? "application/octet-stream" : "*/*");
        if (export) intent.PutExtra(Intent.ExtraTitle, "Meltype.meltype-backup");
        StartActivityForResult(intent, export ? ExportData : ImportData);
    }

    private async Task Transfer(global::Android.Net.Uri uri, bool export)
    {
        if (_transferring) return;
        _transferring = true;
        try
        {
            var directory = FilesDir!.AbsolutePath;
            var resolver = ContentResolver!;
            await Task.Run(() =>
            {
                if (export)
                {
                    var bytes = AndroidTransfer.Export(directory);
                    using var output = resolver.OpenOutputStream(uri, "wt") ?? throw new IOException();
                    output.Write(bytes);
                    return;
                }
                using var input = resolver.OpenInputStream(uri) ?? throw new IOException();
                using var buffer = new MemoryStream();
                var chunk = new byte[8192];
                int n;
                while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + n > AndroidTransfer.Limit) throw new InvalidDataException();
                    buffer.Write(chunk, 0, n);
                }
                AndroidTransfer.Import(directory, buffer.ToArray());
            });
            if (IsDestroyed) return;
            RefreshDictionary();
            Toast.MakeText(this, export ? "書き出しました" : "読み込みました。反映されない場合は端末を再起動してください。", ToastLength.Long)!.Show();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or ArgumentException or Java.Lang.Exception)
        {
            Toast.MakeText(this, export ? "書き出せませんでした。保存先とデータを確認してください。" :
                "読み込めませんでした。Meltypeのバックアップを確認してください。", ToastLength.Long)!.Show();
        }
        finally { _transferring = false; }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (resultCode == Result.Ok && requestCode is ExportData or ImportData && data?.Data is { Scheme: "content" } uri)
        {
            if (requestCode == ExportData) _ = Transfer(uri, true);
            else new global::Android.App.AlertDialog.Builder(this)!.SetTitle("辞書と学習データを読み込みますか？")!
                .SetMessage("ファイルに含まれる種類のデータを置き換えます。今のデータを残す場合は先に書き出してください。")!
                .SetNegativeButton("キャンセル", (_, _) => { })!
                .SetPositiveButton("置き換える", (sender, args) => { _ = Transfer(uri, false); })!.Show();
            return;
        }
        if (requestCode != 501 || resultCode != Result.Ok || data?.Data == null) return;
        try
        {
            using var input = ContentResolver!.OpenInputStream(data.Data)!;
            using var buffer = new MemoryStream(); var chunk = new byte[8192]; int count;
            while ((count = input.Read(chunk, 0, chunk.Length)) > 0) { buffer.Write(chunk, 0, count); if (buffer.Length > 1_000_000) throw new InvalidDataException("辞書ファイルは1MBまでです。"); }
            var result = new AndroidUserDictionary(DictionaryPath).Import(buffer.ToArray()); RefreshDictionary();
            Toast.MakeText(this, $"{result.Added}件登録しました。取り込めない項目は{result.Skipped}件です。", ToastLength.Long)!.Show();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { Toast.MakeText(this, ex is InvalidDataException ? ex.Message : "辞書を読めません。UTF-8／UTF-16の辞書を選んでください。", ToastLength.Long)!.Show(); }
    }
    private TextView Label(string text, int size, Color color)
    {
        var label = new TextView(this) { Text = text, TextSize = size }; label.SetTextColor(color); return label;
    }
    protected override void OnDestroy()
    {
        if (_layoutListener != null) _layoutPreferences?.UnregisterOnSharedPreferenceChangeListener(_layoutListener);
        _layoutListener?.Dispose(); _layoutListener = null;
        base.OnDestroy();
    }
    private sealed class LayoutPreferenceListener(Action changed) : Java.Lang.Object, ISharedPreferencesOnSharedPreferenceChangeListener
    {
        public void OnSharedPreferenceChanged(ISharedPreferences? preferences, string? key)
        { if (key is "layout-mode" or "kana12-english-qwerty" or "kana12-english-tenkey" or "repeat-characters") changed(); }
    }
    protected override void OnResume()
    {
        base.OnResume();
        _refreshPreferences?.Invoke();
        var notificationsWereBlocked = _notificationsWereBlocked;
        RefreshUpdateNotifications();
        if (notificationsWereBlocked && !_notificationsWereBlocked && UpdateNotifications.Enabled(this))
            UpdateNotifications.RefreshSubscription(this);
        var manager = (InputMethodManager)GetSystemService(InputMethodService)!;
        var enabled = manager.EnabledInputMethodList?.Any(method => method.PackageName == PackageName) == true;
        var selected = Settings.Secure.GetString(ContentResolver, Settings.Secure.DefaultInputMethod)?.StartsWith(PackageName + "/", StringComparison.Ordinal) == true;
        if (_setupStatus != null) _setupStatus.Text = selected ? "有効 · Meltypeを選択中" : enabled ? "有効 · キーボード未選択" : "キーボード未設定";
    }
    private void RefreshUpdateNotifications()
    {
        if (_updateNotifications is null) return;
        _refreshingNotifications = true;
        _updateNotifications.Checked = UpdateNotifications.Enabled(this);
        _notificationsWereBlocked = _updateNotifications.Checked && !UpdateNotifications.CanPost(this);
        _updateNotifications.Text = _notificationsWereBlocked
            ? "更新通知（Androidでブロック中）" : "更新通知";
        _refreshingNotifications = false;
    }
    private void SetUpdateNotifications(bool enabled)
    {
        UpdateNotifications.SetEnabled(this, enabled, success => RunOnUiThread(() =>
        {
            if (IsDestroyed) return;
            RefreshUpdateNotifications();
            if (!success && UpdateNotifications.Enabled(this) == enabled) Toast.MakeText(this, "通知の登録を完了できませんでした。通信状態とAndroidの通知設定を確認してください。", ToastLength.Long)!.Show();
        }));
        RefreshUpdateNotifications();
    }
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, global::Android.Content.PM.Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == 77) SetUpdateNotifications(grantResults.Length > 0 && grantResults[0] == global::Android.Content.PM.Permission.Granted);
    }
    private string ReadAsset(string name)
    {
        using var reader = new StreamReader(Assets!.Open(name)); return reader.ReadToEnd();
    }
    private void RunSelfTest(EditText editor)
    {
        var path = Path.Combine(FilesDir!.AbsolutePath, "selftest.txt");
        Task.Run(() =>
        {
            try
            {
                var preview = "";
                var pending = new System.Collections.Concurrent.ConcurrentQueue<Action>();
                using var session = new AndroidInputSession(FilesDir!.AbsolutePath, MozcJniBridge.CreateTransport(this),
                    (_, view) => preview = view?.Text ?? "",
                    () => new Meltype.Ime.ImeField { Traits = [Meltype.Ime.ImeTrait.Private] }, pending.Enqueue);
                void WaitForPreview(Func<string, bool> matches, string error)
                {
                    var deadline = System.Environment.TickCount64 + 5000;
                    while (!matches(preview) && System.Environment.TickCount64 < deadline)
                    {
                        if (pending.TryDequeue(out var action)) action();
                        else Thread.Sleep(10);
                    }
                    if (!matches(preview)) throw new Exception(error + ": " + preview);
                }
                foreach (var c in "kyouhagoogledekensaku") session.Character(c);
                // 先頭の「きょうは」の表記は、文脈や変換結果が届く順番で変わる。
                WaitForPreview(text => text is "今日はgoogleで検索" or "きょうはgoogleで検索", "Mixed live conversion failed");
                foreach (var c in ",.?")
                {
                    session.Character(c);
                    WaitForPreview(text => text.Contains("検索", StringComparison.Ordinal), "Punctuation removed conversion");
                }
                var output = preview;
                RunOnUiThread(() =>
                {
                    try
                    {
                        var connection = editor.OnCreateInputConnection(new EditorInfo())!;
                        connection.SetComposingText(output, 1);
                        if (editor.Text != output) throw new Exception("Editor composition failed");
                        connection.CommitText(output, 1);
                        if (editor.Text != output) throw new Exception("Editor commit duplicated composition");
                        File.WriteAllText(path, "PASS: JNI dictionary, mixed live conversion, punctuation, Android editor composition and commit\n" + output);
                        global::Android.Util.Log.Info("MeltypeSelfTest", "PASS: " + output);
                    }
                    catch (Exception ex) { File.WriteAllText(path, "FAIL: " + ex); global::Android.Util.Log.Error("MeltypeSelfTest", ex.ToString()); }
                });
            }
            catch (Exception ex) { File.WriteAllText(path, "FAIL: " + ex); global::Android.Util.Log.Error("MeltypeSelfTest", ex.ToString()); }
        });
    }
}
