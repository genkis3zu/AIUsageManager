# 設定ウィンドウ Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** トレイのメニューの「設定…」で開く窓で、入力窓を開くキー・テーマ・使用量の通知・対応待ちの通知・サインイン時の起動を選べるようにし、適用でその場で効かせる。

**Architecture:** キーの表示・記録・▲▼ の決まりは `NowDoingHotkey`（`src/Hotkey.cs`）に、`now_doing_hotkey` の行の保存は `ThemeSettings`（`src/Theme.cs`）に足す。新しい `src/SettingsForm.cs` が窓と、窓がトレイアプリに頼む口 `ISettingsHost` を持つ。`TrayContext` は `ISettingsHost` を実装し、キーを起動し直さずに付け直す・止める処理を持ち、メニューの4項目を「設定…」に置き換える。

**Tech Stack:** C# 5 / .NET Framework 4.8 WinForms（`build.ps1` の csc v4.0.30319）。

**Spec:** `docs/superpowers/specs/2026-12-15-settings-window-design.md`

## Global Constraints

- C# 5 で書く: `?.`・`$"…"`・`=>` で書くメンバー・`nameof`・`out var` は使えない。`/warnaserror`。
- 公開リポジトリ。利用者の実際の値・場所・名前をコード・テスト・文書・コミットに書かない。
- `build.ps1` は単独のコマンドで、コミットしてから、出力をファイルに書き出して走らせる（`*> log`）。1つのタスクで「失敗を確かめる」「通ることを確かめる」の2回だけ。Task 1・2 は `-TestsOnly`、Task 3〜5 は `-NoPublish`。文書だけの Task 6 では走らせない。ほかの `csc`・`Tests`・`UiTests` が動いていないことを先に確かめる。
- `Tests.exe` は `src` の `Program.cs`・`PopupForm.cs`・`TrayContext.cs` 以外を全部入れて作る。`SettingsForm.cs` は `TrayContext`・`PopupForm` を参照しない。
- 画面の文言は設計の文書のとおり。作った言い回しを使わない。
  - 項目: 「入力窓を開くキー」「テーマ」「使用量の通知」「対応待ちの通知」「Windowsのサインイン時に起動」
  - テーマ: 「Windowsに合わせる」「ライト」「ダーク」
  - 使用量の通知: 「上限・急増・到達予測」「90%・95%・100%のみ」「通知しない（画面には表示）」
  - 対応待ちの通知: 「3分後、その後10分ごと」「1分後、その後5分ごと」「通知しない」
  - ボタン: 「OK」「キャンセル」「適用(&A)」「クリア」。窓の題名「設定」。メニュー「設定…」
  - 保存できないとき: 「設定を保存できませんでした。今回の起動中のみ適用します。」
- `settings.ini`: 空でないほかの行は中身も順番も変えない。UTF-8 でないファイルは書かない。

## Review Focus

1. 表示倍率 150%・200% で開く → 日本語の項目名・ドロップダウン・ボタンが切れずに窓の中に収まる（Task 4 のテスト「Every control fits inside the settings window」）。
2. 日本語入力がオンのままキーの欄を選ぶ → 変換が始まらず、押した組み合わせがそのまま記録される（Task 4 のテスト「The key box never starts Japanese input」）。
3. 設定ウィンドウを開いたままトレイアプリを終了・サインアウトする → 窓は閉じ、閉じたときにキーの止め・戻しでフックを付け直さない（Task 5 のテスト「Exiting with the settings window open leaves no key behind」）。
4. 「Windowsに合わせる」のまま Windows の色を変える → 開いている設定ウィンドウの色も変わる（Task 5 のテスト「A Windows colour change recolours the open settings window」）。
5. `now_doing_hotkey` の行を手で2つ書いていた → 保存すると最初の行の位置に1行だけ残る（Task 2 のテスト「Two now_doing_hotkey lines become one at the first one's place」）。

---

### Task 1: キーの表示・記録・▲▼ の決まり

**Files:**
- Modify: `src/Hotkey.cs`（`NowDoingHotkey`）
- Test: `tests/NowDoingTests.cs`（「The tray says when the shortcut key is written wrongly…」の Check のあと）

**Interfaces:**
- Produces（すべて `NowDoingHotkey` の static）:
  - `public const string NoKey = "なし";`
  - `public static string Display(string value)` — 欄に出す文字。空・null は `NoKey`。2回押しの名前（大文字小文字を問わない）は「Ctrl × 2回」「左Ctrl × 2回」「右Ctrl × 2回」、Shift・Alt も同じ形。`Parse` できる同時押しは `Canonical`。`Parse` できない値は前後の空白を除いた書いてある文字のまま。
  - `public static string Canonical(NowDoingHotkey key)` — 「Ctrl」「Alt」「Shift」「Win」をこの順に `+` でつなぎ、最後にキー（A〜Z はその字、`D0`〜`D9` は「0」〜「9」、F1〜F24 は「F1」〜「F24」、Space は「Space」）。
  - `public static string Recorded(Keys keyData, bool winDown)` — 欄で押された組み合わせの `settings.ini` の値（`Canonical` の形）。Ctrl・Alt・Shift のうち2つ以上と、A〜Z・`D0`〜`D9`・F1〜F24・Space のどれかでないとき、または `winDown` のときは null。
  - `public static string Step(string value, int direction)` — ▲（-1）▼（+1）。2回押しの名前の並び（今の `DoubleNames` の順: `DoubleCtrl`, `DoubleLeftCtrl`, `DoubleRightCtrl`, `DoubleShift`, `DoubleLeftShift`, `DoubleRightShift`, `DoubleAlt`, `DoubleLeftAlt`, `DoubleRightAlt`）を輪にして次・前を返す。2回押しでない値（null・同時押し・書き方の違う値）からは、どちらの向きでも `DoubleCtrl`。

- [ ] **Step 1: 失敗するテストを書く**

```csharp
Check("The settings window shows the key the way people read it", () => {
    Assert(NowDoingHotkey.Display(null) == "なし" && NowDoingHotkey.Display("  ") == "なし");
    Assert(NowDoingHotkey.Display("DoubleRightCtrl") == "右Ctrl × 2回" && NowDoingHotkey.Display("doublectrl") == "Ctrl × 2回" && NowDoingHotkey.Display("DoubleLeftAlt") == "左Alt × 2回");
    Assert(NowDoingHotkey.Display(" ctrl + alt + n ") == "Ctrl+Alt+N" && NowDoingHotkey.Display("Win+Shift+F12") == "Shift+Win+F12" && NowDoingHotkey.Display("Alt+1") == "Alt+1");
    Assert(NowDoingHotkey.Display(" Shift+N ") == "Shift+N");
});
Check("The settings window records only combinations with two of Ctrl, Alt and Shift", () => {
    Assert(NowDoingHotkey.Recorded(Keys.Control | Keys.Alt | Keys.N, false) == "Ctrl+Alt+N");
    Assert(NowDoingHotkey.Recorded(Keys.Control | Keys.Shift | Keys.F12, false) == "Ctrl+Shift+F12");
    Assert(NowDoingHotkey.Recorded(Keys.Alt | Keys.Shift | Keys.D1, false) == "Alt+Shift+1");
    Assert(NowDoingHotkey.Recorded(Keys.Control | Keys.Alt | Keys.Shift | Keys.Space, false) == "Ctrl+Alt+Shift+Space");
    foreach (Keys refused in new[] { Keys.Control | Keys.C, Keys.Control | Keys.V, Keys.Control | Keys.A, Keys.Alt | Keys.F4, Keys.Alt | Keys.Space,
        Keys.Control | Keys.Space, Keys.Control | Keys.Alt | Keys.Menu, Keys.Control | Keys.Alt | Keys.OemPeriod, Keys.Control | Keys.Alt | Keys.Enter, Keys.Shift | Keys.A, Keys.N })
        Assert(NowDoingHotkey.Recorded(refused, false) == null);
    Assert(NowDoingHotkey.Recorded(Keys.Control | Keys.Alt | Keys.N, true) == null);
    Assert(NowDoingHotkey.Parse(NowDoingHotkey.Recorded(Keys.Control | Keys.Shift | Keys.F12, false)) != null);
});
Check("▲▼ goes round the nine double presses", () => {
    Assert(NowDoingHotkey.Step(null, 1) == "DoubleCtrl" && NowDoingHotkey.Step("Ctrl+Alt+N", -1) == "DoubleCtrl" && NowDoingHotkey.Step("Shift+N", 1) == "DoubleCtrl");
    Assert(NowDoingHotkey.Step("DoubleCtrl", 1) == "DoubleLeftCtrl" && NowDoingHotkey.Step("DoubleCtrl", -1) == "DoubleRightAlt" && NowDoingHotkey.Step("DoubleRightAlt", 1) == "DoubleCtrl");
    Assert(NowDoingHotkey.Step("doublerightctrl", 1) == "DoubleShift");
});
```

（`tests/NowDoingTests.cs` の先頭に `using Keys = System.Windows.Forms.Keys;` を足す。`using System.Windows.Forms;` は足さない。ほかの型の名前とぶつかるため。）

- [ ] **Step 2: コミットして `build.ps1 -TestsOnly` を走らせ、失敗を確かめる**

Expected: `Test compile failed`（`Display`・`Recorded`・`Step` がない）。

- [ ] **Step 3: `src/Hotkey.cs` に上の5つを足す**

`Display` の2回押しの文字は、名前の配列と同じ並びの配列（「Ctrl × 2回」「左Ctrl × 2回」…）を引く。

- [ ] **Step 4: `build.ps1 -TestsOnly` で通ることを確かめる**

Expected: `RESULT … passed, 0 failed`、上の3つが PASS。

- [ ] **Step 5: コミット**

---

### Task 2: `now_doing_hotkey` の行の保存

**Files:**
- Modify: `src/Theme.cs`（`ThemeSettings`）
- Test: `tests/NowDoingTests.cs`（「A settings.ini that is not UTF-8 is never rewritten」の Check のあと。同じ `dir` を使う）

**Interfaces:**
- Produces: `public bool SaveHotkey(string value)`（`ThemeSettings`）— `now_doing_hotkey` の行だけを書き換える。
  - 行があれば最初の行の位置で `now_doing_hotkey=<value>` に置き換え、2つ目からの同じ行は消す。
  - 行がなく `value` があれば、ファイルの末尾に足す（ファイルが改行で終わっていなければ先に改行を足す）。
  - `value` が null か空白だけなら、その行を消す。
  - ほかの行は、空行・行末の空白・改行の種類（CRLF/LF）も含めてそのまま残す。足す行の改行は、ファイルにある改行（なければ `\r\n`）に合わせる。
  - ファイルがなければ、その1行だけのファイルを作る。
  - UTF-8 として読めないファイルは書かず false。書き方は今の `Save` と同じ（`.tmp` に書いて `File.Replace`、IO の例外は false）。

- [ ] **Step 1: 失敗するテストを書く**

```csharp
Check("Saving the key changes only the now_doing_hotkey line, where it is", () => {
    string ini = Path.Combine(dir, "hotkey.ini");
    string before = "theme=light\r\n\r\nnow_doing_note=C:\\N\\日誌.md\r\nnow_doing_hotkey=DoubleRightAlt\r\nnow_doing_button1=text:⏱️ \r\n";
    File.WriteAllText(ini, before, new UTF8Encoding(false));
    var settings = new ThemeSettings(ini);
    Assert(settings.SaveHotkey("DoubleRightCtrl") && File.ReadAllText(ini) == before.Replace("DoubleRightAlt", "DoubleRightCtrl"));
    Assert(NowDoingSettings.Load(ini).Hotkey == "DoubleRightCtrl");
    Assert(settings.SaveHotkey(null) && File.ReadAllText(ini) == before.Replace("now_doing_hotkey=DoubleRightAlt\r\n", ""));
    Assert(settings.SaveHotkey("Ctrl+Alt+N") && File.ReadAllText(ini) == before.Replace("now_doing_hotkey=DoubleRightAlt\r\n", "") + "now_doing_hotkey=Ctrl+Alt+N\r\n");
    File.WriteAllText(ini, "theme=dark", new UTF8Encoding(false));
    Assert(settings.SaveHotkey("DoubleShift") && File.ReadAllText(ini) == "theme=dark\r\nnow_doing_hotkey=DoubleShift\r\n");
    File.WriteAllText(ini, "a=1\nnow_doing_hotkey=DoubleCtrl\n", new UTF8Encoding(false));
    Assert(settings.SaveHotkey("DoubleAlt") && File.ReadAllText(ini) == "a=1\nnow_doing_hotkey=DoubleAlt\n");
    File.Delete(ini);
    Assert(settings.SaveHotkey("DoubleCtrl") && File.ReadAllText(ini) == "now_doing_hotkey=DoubleCtrl\r\n");
});
Check("Two now_doing_hotkey lines become one at the first one's place", () => {
    string ini = Path.Combine(dir, "hotkey-twice.ini");
    File.WriteAllText(ini, "now_doing_hotkey=DoubleCtrl\r\nnow_doing_note=C:\\N\\a.md\r\nnow_doing_hotkey=Ctrl+Alt+N\r\n", new UTF8Encoding(false));
    Assert(new ThemeSettings(ini).SaveHotkey("DoubleShift") && File.ReadAllText(ini) == "now_doing_hotkey=DoubleShift\r\nnow_doing_note=C:\\N\\a.md\r\n");
});
Check("A settings.ini that is not UTF-8 never gets the key", () => {
    string ini = Path.Combine(dir, "sjis-hotkey.ini");
    byte[] sjis = { 0x6E, 0x6F, 0x77, 0x5F, 0x64, 0x6F, 0x69, 0x6E, 0x67, 0x5F, 0x6E, 0x6F, 0x74, 0x65, 0x3D, 0x43, 0x3A, 0x5C, 0x93, 0xFA, 0x8E, 0x8F, 0x0D, 0x0A };
    File.WriteAllBytes(ini, sjis);
    Assert(!new ThemeSettings(ini).SaveHotkey("Ctrl+Alt+N") && Convert.ToBase64String(File.ReadAllBytes(ini)) == Convert.ToBase64String(sjis));
});
```

- [ ] **Step 2: コミットして `build.ps1 -TestsOnly` を走らせ、失敗を確かめる**

Expected: `Test compile failed`（`SaveHotkey` がない）。

- [ ] **Step 3: `ThemeSettings.SaveHotkey` を足す**

読み込みは今の `Save` と同じ厳密な UTF-8（BOM は読み飛ばす）。行は `\n` で分け、各行の末尾の `\r` を覚えておいて書き戻す。キーは `=` の前を Trim したもの。

- [ ] **Step 4: `build.ps1 -TestsOnly` で通ることを確かめる**

- [ ] **Step 5: コミット**

---

### Task 3: トレイアプリがキーを付け直す・止める

**Files:**
- Modify: `src/TrayContext.cs`（コンストラクターの `now_doing_hotkey` の部分、`ExitThreadCore`）
- Test: `tests/UiTests.cs`（`CheckHotkeyAndDrag` の、`DoubleRightShift` で作る `TrayContext` のブロックの中）

**Interfaces:**
- Consumes: `NowDoingHotkey.Parse`・`NowDoingHotkey.Problem`、`DoubleTapHook`、`HotkeyWindow`（今のもの）。
- Produces（`TrayContext`。`HotkeyProblem`・`PauseHotkey`・`ResumeHotkey` は Task 5 で `ISettingsHost` の実装になるので `public` にする。クラスが `internal` なので外には出ない）:
  - `internal string HotkeyValue { get; }` — 使おうとしている値（`now_doing_hotkey` の書き方。なしは null）。
  - `public string HotkeyProblem { get; }` — その値が働いていない理由（`NowDoingHotkey.Problem` の文言）。働いている・なしは null。
  - `internal string UseHotkey(string value)` — 今のフック・ショートカットキーを外し、`value` を付ける。止めている状態も解く。`HotkeyValue`・`HotkeyProblem` を更新し、`HotkeyProblem` を返す。
  - `public void PauseHotkey()` — 今のフック・ショートカットキーを外す（`HotkeyValue` は変えない）。止めている間に何度呼んでも同じ。
  - `public void ResumeHotkey()` — 止めていたときだけ `HotkeyValue` を付け直す。止めていないとき・終了中は何もしない。
- コンストラクターは `UseHotkey(nowDoingHotkey)` を呼び、問題があれば今と同じ通知を出す。`ExitThreadCore` は付いているものを外す。

- [ ] **Step 1: 失敗するテストを書く**（`tray.ExitThread()` の前に足す）

```csharp
Assert(tray.HotkeyValue=="DoubleRightShift"&&tray.HotkeyProblem==null,"The tray app knows which key it uses");
Assert(tray.UseHotkey("Ctrl+Alt+Shift+F24")==null&&Field<DoubleTapHook>(tray,"nowDoingTap")==null&&!tap.Installed&&Field<HotkeyWindow>(tray,"nowDoingKey").Registered,"The tray app swaps the key without a restart");
using(var held=new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F23"),()=>{}))
    Assert(tray.UseHotkey("Ctrl+Alt+Shift+F23")=="ショートカット「Ctrl+Alt+Shift+F23」は、ほかのアプリが使っているため使えません"&&tray.HotkeyProblem!=null,"A key another app holds is reported");
tray.UseHotkey("Ctrl+Alt+Shift+F24");tray.PauseHotkey();tray.PauseHotkey();
using(var free=new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F24"),()=>{}))Assert(free.Registered&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"Pausing gives the key back to Windows");
tray.ResumeHotkey();tray.ResumeHotkey();
Assert(Field<HotkeyWindow>(tray,"nowDoingKey").Registered&&tray.HotkeyProblem==null,"Resuming takes the key again, once");
Assert(tray.UseHotkey(null)==null&&tray.HotkeyValue==null&&Field<HotkeyWindow>(tray,"nowDoingKey")==null&&Field<DoubleTapHook>(tray,"nowDoingTap")==null,"Choosing no key removes it");
```

（ブロックの最後の「The tray app removes the keyboard hook when it exits」の Assert は、`tray.UseHotkey("DoubleRightShift")` を呼んで新しい `tap` を取り直してから行う。）

- [ ] **Step 2: コミットして `build.ps1 -NoPublish` を走らせ、失敗を確かめる**

Expected: `UI test compile failed`（`HotkeyValue` などがない）。

- [ ] **Step 3: `TrayContext` に上の5つを足し、コンストラクターの今の付け方（`hotkey`・`hotkeyReady`・`hotkeyProblem` の5行）を `UseHotkey` に置き換える**

- [ ] **Step 4: `build.ps1 -NoPublish` で通ることを確かめる**

- [ ] **Step 5: コミット**

---

### Task 4: 設定ウィンドウ

**Files:**
- Create: `src/SettingsForm.cs`
- Test: `tests/UiTests.cs`（新しい `static void CheckSettingsForm()` と、テスト用の `FakeSettingsHost`。`CheckHotkeyAndDrag();` の次の行で呼ぶ）

**Interfaces:**
- Consumes: Task 1 の `NowDoingHotkey.Display`・`Recorded`・`Step`・`NoKey`。`ThemeMode`・`NotificationMode`・`WaitingNoticeMode`・`ThemePalette`。
- Produces（`src/SettingsForm.cs`）:

```csharp
internal sealed class SettingsValues
{
    public string Hotkey;            // settings.ini の書き方。なしは null
    public ThemeMode Theme;
    public NotificationMode Notifications;
    public WaitingNoticeMode Waiting;
    public bool StartAtSignIn;
    public SettingsValues Copy();
    public bool Same(SettingsValues other);   // 5つとも同じか。Hotkey は SameHotkey で比べる
    public static bool SameHotkey(string a, string b); // 前後の空白を除き、大文字小文字を問わずに比べる。null と空白だけは同じ
}
internal sealed class SettingsOutcome
{
    public string HotkeyProblem, SaveProblem, StartupProblem;
    public bool Succeeded { get; }   // 3つとも null
}
internal interface ISettingsHost
{
    SettingsValues Current();        // トレイアプリが今使っている値
    string HotkeyProblem { get; }    // 今のキーが働いていない理由。働いている・なしは null
    bool CanStartAtSignIn { get; }
    ThemePalette Palette { get; }
    SettingsOutcome Apply(SettingsValues wanted);
    void PauseHotkey();
    void ResumeHotkey();
}
internal sealed class SettingsForm : Form
{
    public const string KeyHint = "Ctrl・Alt・Shift のうち2つ以上と、英字・数字・F1〜F24・Space を一緒に押します。押しても入らないときは、ほかのアプリがその組み合わせを使っています。";
    public const string SaveFailed = "設定を保存できませんでした。今回の起動中のみ適用します。";
    public SettingsForm(ISettingsHost host);
    public SettingsValues Shown { get; }       // 今の欄・選択の値
    public TextBox KeyBox { get; }
    public Label KeyNote { get; }              // 案内か、キーが働かない理由（理由は赤）
    public Label Status { get; }               // 保存・サインイン時の起動の問題
    public ComboBox ThemeChoice { get; }
    public ComboBox NoticeChoice { get; }
    public ComboBox WaitingChoice { get; }
    public CheckBox StartChoice { get; }       // CanStartAtSignIn のときだけ Visible
    public Button OkButton { get; }
    public Button CancelChoice { get; }
    public Button ApplyButton { get; }
    public Button ClearButton { get; }
    public Button UpButton { get; }            // ▲ = Step(-1)
    public Button DownButton { get; }          // ▼ = Step(+1)
    public bool Recording { get; }             // キーの欄が選ばれていて、キーを止めている
    public void Choose(SettingsValues values); // 欄と選択をこの値にする（開いたとき・適用のあと・テスト）
    public void ApplyPalette(ThemePalette palette);
    internal bool RecordKey(Keys keyData, bool winDown); // キーの欄で押されたキー。欄が引き受けたら true
}
```

- 動き（テストが確かめる）:
  - 開いたら `Choose(host.Current())`。`KeyNote` は `host.HotkeyProblem` があればそれを赤で、なければ `KeyHint`。
  - 「適用」は、`Shown` が開いたとき（または最後の適用のあと）の値と違うとき、または `host.HotkeyProblem` があるときだけ押せる。
  - `RecordKey`: `NowDoingHotkey.Recorded` が値を返せば記録して true。Tab・Esc・Enter・Alt+F4 は false（ふつうの動きに任せる。Enter は OK）。それ以外は何もせず true（Alt+文字をボタンのアクセスキーにしない）。`KeyBox` はこれを `ProcessCmdKey` から呼び、`winDown` は `GetKeyState(VK_LWIN/VK_RWIN)` で求める。
  - `KeyBox` に入ったら `host.PauseHotkey()`、出たら `host.ResumeHotkey()`。`KeyBox` は読み取り専用で、`ImeMode = ImeMode.Disable`。
  - 適用: キーを止めていたら先に `host.ResumeHotkey()`、`host.Apply(Shown)`、そのあと `Choose(host.Current())`・`ApplyPalette(host.Palette)`。`HotkeyProblem` は `KeyNote` に赤で、`SaveProblem`・`StartupProblem` は `Status` に出す。`KeyBox` がまだ選ばれていたら `host.PauseHotkey()` をもう一度呼ぶ。
  - OK: 適用して `Succeeded` なら閉じる。キャンセル・×・Esc: `Apply` を呼ばずに閉じる。
- 配置・大きさ・▲▼ の見た目は builder の判断（ほかの窓と同じく 96 DPI の値に `DeviceDpi / 96f` を掛け、`OnDpiChanged` で並べ直す）。

- [ ] **Step 1: 失敗するテストを書く**

`FakeSettingsHost`（`ISettingsHost` を実装）のフィールド: `public SettingsValues Values; public string Problem; public bool CanStart; public ThemePalette Colours; public SettingsOutcome NextOutcome = new SettingsOutcome(); public List<string> Calls = new List<string>();`。`Current()` は `Values.Copy()`、`HotkeyProblem` は `Problem`、`CanStartAtSignIn` は `CanStart`、`Palette` は `Colours`。`Apply` は `Calls` に "Apply" を足し、`NextOutcome.HotkeyProblem` が null のときだけ `Values = wanted.Copy()` にして、`NextOutcome` を返す。`PauseHotkey`・`ResumeHotkey` は `Calls` に "Pause"・"Resume" を足す。

```csharp
static void CheckSettingsForm()
{
    var host=new FakeSettingsHost{Values=new SettingsValues{Hotkey="DoubleRightCtrl",Theme=ThemeMode.Dark,Notifications=NotificationMode.All,Waiting=WaitingNoticeMode.Standard},CanStart=true,Colours=ThemePalette.Dark};
    using(var form=new SettingsForm(host))
    {
        form.Show();Application.DoEvents();
        Assert(form.Text=="設定"&&form.KeyBox.Text=="右Ctrl × 2回"&&form.ThemeChoice.Text=="ダーク"&&form.NoticeChoice.Text=="上限・急増・到達予測"&&form.WaitingChoice.Text=="3分後、その後10分ごと"&&form.StartChoice.Visible&&!form.StartChoice.Checked,"The settings window shows the values in use");
        Assert(!form.ApplyButton.Enabled&&form.KeyNote.Text==SettingsForm.KeyHint&&form.BackColor==ThemePalette.Dark.Surface,"Nothing to apply at first, the hint is shown and the colours follow the theme");
        Assert(form.Controls.Cast<Control>().Where(c=>c.Visible).All(c=>form.ClientRectangle.Contains(c.Bounds)),"Every control fits inside the settings window");
        Assert(form.KeyBox.ImeMode==ImeMode.Disable&&form.KeyBox.ReadOnly,"The key box never starts Japanese input");
        form.KeyBox.Focus();Application.DoEvents();
        Assert(form.Recording&&host.Calls.Last()=="Pause","Choosing the key box stops the input window's key");
        Assert(form.RecordKey(Keys.Control|Keys.V,false)&&form.KeyBox.Text=="右Ctrl × 2回","Ctrl+V is not recorded");
        Assert(form.RecordKey(Keys.Alt|Keys.A,false)&&host.Calls.Count(c=>c=="Apply")==0,"Alt+A in the key box does not press 適用");
        Assert(!form.RecordKey(Keys.Tab,false)&&!form.RecordKey(Keys.Escape,false)&&!form.RecordKey(Keys.Enter,false)&&!form.RecordKey(Keys.Alt|Keys.F4,false),"Tab, Esc, Enter and Alt+F4 keep their usual meaning");
        Assert(form.RecordKey(Keys.Control|Keys.Alt|Keys.N,false)&&form.KeyBox.Text=="Ctrl+Alt+N"&&form.Shown.Hotkey=="Ctrl+Alt+N"&&form.ApplyButton.Enabled,"Pressing a combination records it");
        form.ApplyButton.PerformClick();Application.DoEvents();
        Assert(host.Values.Hotkey=="Ctrl+Alt+N"&&!form.ApplyButton.Enabled&&host.Calls.SkipWhile(c=>c!="Apply").Skip(1).LastOrDefault()=="Pause"&&form.Recording,"Applying while the key box is chosen keeps the key stopped afterwards");
        form.ThemeChoice.Focus();Application.DoEvents();
        Assert(!form.Recording&&host.Calls.Last()=="Resume","Leaving the key box gives the key back");
        form.DownButton.PerformClick();Assert(form.Shown.Hotkey=="DoubleCtrl"&&form.KeyBox.Text=="Ctrl × 2回","▼ chooses the first double press");
        form.UpButton.PerformClick();Assert(form.Shown.Hotkey=="DoubleRightAlt","▲ goes back round");
        form.ClearButton.PerformClick();Assert(form.Shown.Hotkey==null&&form.KeyBox.Text=="なし","クリア chooses no key");
        host.NextOutcome=new SettingsOutcome{HotkeyProblem="ショートカット「Ctrl+Alt+M」は、ほかのアプリが使っているため使えません"};
        form.RecordKey(Keys.Control|Keys.Alt|Keys.M,false);form.ApplyButton.PerformClick();
        Assert(form.KeyNote.Text==host.NextOutcome.HotkeyProblem&&form.KeyNote.ForeColor==ThemePalette.Dark.Red&&form.KeyBox.Text=="Ctrl+Alt+N","A key that cannot be used is not kept and the reason is shown");
        host.NextOutcome=new SettingsOutcome{SaveProblem=SettingsForm.SaveFailed};
        form.ThemeChoice.SelectedIndex=1;host.Colours=ThemePalette.Light;form.OkButton.PerformClick();Application.DoEvents();
        Assert(form.Visible&&form.Status.Text==SettingsForm.SaveFailed&&form.BackColor==ThemePalette.Light.Surface,"OK keeps the window open when something went wrong, and the colours change at once");
        host.NextOutcome=new SettingsOutcome();form.WaitingChoice.SelectedIndex=2;form.OkButton.PerformClick();Application.DoEvents();
        Assert(!form.Visible&&host.Values.Waiting==WaitingNoticeMode.Off,"OK applies and closes");
    }
    var broken=new FakeSettingsHost{Values=new SettingsValues{Hotkey="Shift+N"},Problem="settings.ini の now_doing_hotkey「Shift+N」の書き方が違います（例: Ctrl+Alt+N、DoubleCtrl）",CanStart=false,Colours=ThemePalette.Light};
    using(var form=new SettingsForm(broken))
    {
        form.Show();Application.DoEvents();
        Assert(form.KeyBox.Text=="Shift+N"&&form.KeyNote.Text==broken.Problem&&form.ApplyButton.Enabled&&!form.StartChoice.Visible,"A key that is not working shows why, and can be applied again as it is");
        form.ThemeChoice.SelectedIndex=2;form.CancelChoice.PerformClick();Application.DoEvents();
        Assert(!form.Visible&&broken.Calls.Count(c=>c=="Apply")==0,"キャンセル closes without applying");
    }
}
```

- [ ] **Step 2: コミットして `build.ps1 -NoPublish` を走らせ、失敗を確かめる**

Expected: `Test compile failed`（`SettingsForm` がない）。

- [ ] **Step 3: `src/SettingsForm.cs` を作る**

- [ ] **Step 4: `build.ps1 -NoPublish` で通ることを確かめる**

- [ ] **Step 5: コミット**

---

### Task 5: トレイアプリにつなぎ、メニューを置き換える

**Files:**
- Modify: `src/TrayContext.cs`
- Test: `tests/UiTests.cs`（今のメニューのテストを直す。新しい Assert を足す）

**Interfaces:**
- Consumes: Task 3 の `UseHotkey`・`PauseHotkey`・`ResumeHotkey`・`HotkeyValue`・`HotkeyProblem`。Task 2 の `SaveHotkey`。Task 4 の `ISettingsHost`・`SettingsForm`・`SettingsValues`・`SettingsOutcome`。
- Produces:
  - `TrayContext : ApplicationContext, ISettingsHost`。`Current()` は `themeMode`・`notificationMode`・`waitingMode`・`HotkeyValue`・`StartAtSignIn.IsOn(startup, …)`（`startup` が null なら false）。`CanStartAtSignIn` は `startup != null`。`Palette` は `ThemePalette.Resolve(themeMode)`。
  - `Apply(wanted)`:
    - テーマ・使用量の通知・対応待ちの通知は、変わったものだけ今のメニューと同じく値を変えて `ApplyTheme()`、`settings.Save`・`SaveNotifications`・`SaveWaiting`。保存に失敗したら `SaveProblem = SettingsForm.SaveFailed`。
    - サインイン時の起動は、変わったときだけ `StartAtSignIn.Change` を呼ぶ。警告が返ったら `StartupProblem` にする。
    - キーは、`HotkeyValue` と違うとき（`SettingsValues.SameHotkey`）か `HotkeyProblem` があるときだけ。`previous = HotkeyValue`、`problem = UseHotkey(wanted.Hotkey)`。`problem` があり `wanted.Hotkey` が空でなければ `UseHotkey(previous)` に戻して `HotkeyProblem = problem`（保存しない）。問題がなければ `settings.SaveHotkey(wanted.Hotkey)`、失敗したら `SaveProblem = SettingsForm.SaveFailed`。
  - メニュー: `themeMenu`・`notificationMenu`・`waitingMenu`・`startupMenu` のフィールド、`AddThemeChoice`・`AddNotificationChoice`・`AddWaitingChoice`、`ApplyTheme` のそれらの行、`menu.Opening` のサインイン時の起動の行を消す。`readonly ToolStripMenuItem settingsMenu = new ToolStripMenuItem("設定…")` を「Windows ウィジェット」のあと、区切り線の前に置く。
  - サインイン時の起動の警告は窓に出すので、`warnStartup` のフィールドとコンストラクターの `startupWarning` 引数を消す（読まれないフィールドは `/warnaserror` で止まる）。テストの `startupWarning:` も消す。
  - `SettingsForm settingsWindow` と `void OpenSettings()`: 開いていれば前に出し（`Activate()`）、なければ作って `Show()`。閉じたら null に戻す。`ApplyTheme()` は開いている窓にも `ApplyPalette` する。`ExitThreadCore` は、キーを外す前に窓を閉じる（`ResumeHotkey` は終了中は何もしないので、閉じても付け直さない）。

- [ ] **Step 1: テストを直し、足す**

テスト用の手助け（`UiTests.cs`）:

```csharp
static SettingsForm OpenSettings(TrayContext context)
{
    Field<ContextMenuStrip>(context,"menu").Items.Cast<ToolStripItem>().First(i=>i.Text=="設定…").PerformClick();Application.DoEvents();
    return Field<SettingsForm>(context,"settingsWindow");
}
static SettingsResultForTest ApplySettings(TrayContext context,Action<SettingsValues> change)
{
    // 開いたまま次のテストに進むと、一覧の窓の表示や前に出る動きに影響するため、適用したら閉じる。
    var form=OpenSettings(context);var values=form.Shown;change(values);form.Choose(values);form.ApplyButton.PerformClick();Application.DoEvents();
    string status=form.Status.Text;bool checkedNow=form.StartChoice.Checked;form.Close();Application.DoEvents();
    return new SettingsResultForTest{Status=status,StartChecked=checkedNow};
}
sealed class SettingsResultForTest { public string Status; public bool StartChecked; }
```

直すテスト:
- 736〜767行のテーマ: `themes` のメニュー項目の代わりに `ApplySettings(context,v=>v.Theme=ThemeMode.Light)` などを使う。「Startup restores selected dark appearance」は `OpenSettings(context).ThemeChoice.Text=="ダーク"` で確かめ、その窓を閉じる（開いたままにしない）。「Both menu levels follow selected appearance」は `menu.BackColor` と `widgets.DropDown.BackColor` で確かめる。`CaptureMenu(menu,themes)` は `widgets` を渡す。
- 803行の通知: `ApplySettings(context,v=>v.Notifications=NotificationMode.Off)`。
- 859行: 「A test run without its own sign-in store …」は `!OpenSettings(context).StartChoice.Visible` で確かめ、窓を閉じる。
- 866行の対応待ち: `ApplySettings(context,v=>v.Waiting=WaitingNoticeMode.Off)`。
- 909〜919行のサインイン時の起動: `ApplySettings(context,v=>v.StartAtSignIn=true)` などに直す。「The menu shows an entry added outside the app when it opens」は、窓を閉じて開き直すと `StartChoice.Checked` になる、に直す。失敗のときは `ApplySettings` の戻り値で `Status==StartAtSignIn.CouldNotChange&&StartChecked`（実際の状態に戻る）を確かめる。警告は窓に出すので、通知の数を数える Assert は消す。

足すテスト（`CheckHotkeyAndDrag` の `DoubleRightShift` のブロックのあとに、新しい `TrayContext`（`hookFixture` の別の `settings.ini`、`nowDoingHotkey:"DoubleRightShift"`）で）:

```csharp
var items=Field<ContextMenuStrip>(tray,"menu").Items.Cast<ToolStripItem>().Select(i=>i.Text).ToArray();
Assert(items.Contains("設定…")&&!items.Contains("テーマ")&&!items.Contains("通知")&&!items.Contains("対応待ちの通知")&&!items.Contains("Windowsのサインイン時に起動"),"The tray menu has 設定… instead of the four setting items");
var window=OpenSettings(tray);Assert(OpenSettings(tray)==window&&Application.OpenForms.OfType<SettingsForm>().Count()==1,"Choosing 設定… twice shows one window");
window.KeyBox.Focus();Application.DoEvents();Assert(Field<DoubleTapHook>(tray,"nowDoingTap")==null,"While the key box is chosen the double press does not open the input window");
window.RecordKey(Keys.Control|Keys.Alt|Keys.Shift|Keys.F24,false);window.ApplyButton.PerformClick();window.ThemeChoice.Focus();Application.DoEvents();
Assert(Field<HotkeyWindow>(tray,"nowDoingKey").Registered&&File.ReadAllText(ini).Contains("now_doing_hotkey=Ctrl+Alt+Shift+F24"),"A recorded key works at once and is saved");
using(new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F22"),()=>{})) {
    window.RecordKey(Keys.Control|Keys.Alt|Keys.Shift|Keys.F22,false);window.ApplyButton.PerformClick();Application.DoEvents();
    Assert(window.KeyNote.Text.Contains("ほかのアプリが使っている")&&tray.HotkeyValue=="Ctrl+Alt+Shift+F24"&&File.ReadAllText(ini).Contains("now_doing_hotkey=Ctrl+Alt+Shift+F24"),"A key another app holds is not saved and the previous key keeps working");
}
window.ClearButton.PerformClick();window.ApplyButton.PerformClick();Application.DoEvents();
Assert(tray.HotkeyValue==null&&!File.ReadAllText(ini).Contains("now_doing_hotkey")&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"クリア and 適用 remove the key and its line");
var colours=typeof(TrayContext).GetMethod("OnUserPreferenceChanged",BindingFlags.Instance|BindingFlags.NonPublic);
var system=window.Shown;system.Theme=ThemeMode.System;window.Choose(system);window.ApplyButton.PerformClick();Task.Run(()=>colours.Invoke(tray,new object[]{null,new UserPreferenceChangedEventArgs(UserPreferenceCategory.General)})).Wait();
Assert(Pump(()=>window.BackColor==ThemePalette.Resolve(ThemeMode.System).Surface),"A Windows colour change recolours the open settings window");
window.KeyBox.Focus();Application.DoEvents();tray.ExitThread();
Assert(window.IsDisposed&&Field<DoubleTapHook>(tray,"nowDoingTap")==null&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"Exiting with the settings window open leaves no key behind");
```

（`ini` はその `TrayContext` に渡した `settings.ini` の場所。もう1つ、`nowDoingHotkey:"Shift+N"` の `TrayContext` で `OpenSettings(tray).KeyNote.Text` が「書き方が違います」の文言で、`ApplyButton.Enabled` であることを確かめる。）

- [ ] **Step 2: コミットして `build.ps1 -NoPublish` を走らせ、失敗を確かめる**

Expected: `UI tests failed`（「設定…」がない、など）。

- [ ] **Step 3: `TrayContext` を上の Produces のとおりに直す**

- [ ] **Step 4: `build.ps1 -NoPublish` で通ることを確かめる**

Expected: `RESULT … passed, 0 failed` と `RESULT … UI checks passed`。

- [ ] **Step 5: コミット**

---

### Task 6: 文書

**Files:**
- Modify: `README.md`（操作の表の「テーマ」「通知」「Windowsのサインイン時に起動」の行を「右クリック → 設定…」の1行にまとめる）、`docs/portable-readme.md`（10・12行）、`docs/privacy.md`（68・72行。キーも設定ウィンドウから `settings.ini` に保存すること）、`docs/data-sources.md`（104行）、`docs/streamdeck-guide.md`（122・127・285・375行。`now_doing_hotkey` は設定ウィンドウの「入力窓を開くキー」でも変えられ、適用ですぐ効くこと。窓で記録できるのは修飾キー2つ以上の組み合わせと2回押しで、修飾キー1つの組み合わせは `settings.ini` に手で書けば今までどおり使えること）、`docs/design.md`（10・27行とファイルの表に `SettingsForm.cs`）、`docs/verification.md`（63行のメニュー選択の記述）

- [ ] **Step 1: 上の箇所を直す**（ビルドは走らせない）
- [ ] **Step 2: `git grep -n -E "右クリック → (テーマ|通知)|「(対応待ちの通知|Windowsのサインイン時に起動)」|起動し直すと使われます" -- README.md docs/*.md` を読み、メニューから選ぶ案内のまま残っている行がないことを確かめる**
- [ ] **Step 3: コミット**
