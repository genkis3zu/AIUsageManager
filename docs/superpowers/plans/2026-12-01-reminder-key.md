# Stream Deck「リマインダー」キーと「まだのこと」の窓 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stream Deck のキーが今日の日誌のまだのことを1つずつ出し（時刻が来たらその項目に切り替わる）、アプリの「まだのこと」の窓で一覧・着手・済みができるようにする。

**Architecture:** キー（Node のプラグイン）とアプリ（C# の窓）が、それぞれ同じ利用者のスクリプトを自分で動かし、「一覧の形」だけを読む。両者は長押しの `--reminder-note` でだけつながる。日誌の決まりは保管庫のスクリプト（`list.py --reminder`・`done.py`）に置く。

**Tech Stack:** C# 5 / .NET Framework 4.8 WinForms（`build.ps1` の csc）、Node 24 の CommonJS（npm の依存なし・`node --test`）、Python 3（保管庫のスクリプト・pytest）。

**Spec:** `docs/superpowers/specs/2026-12-01-reminder-key-design.md`（日誌の決まりは、保管庫の `claudedocs/plans/2026-12-01-リマインダーキー vault側の仕様.md`）

## Global Constraints

- 公開リポジトリ。保管庫の場所・日誌の中身・仕事やプロジェクトの名前・この PC のことは、コード・テスト・文書・コミットに書かない。日誌の決まりは保管庫の側にだけ書く。例は一般的なもの（`C:\Notes`・`打ち合わせの資料を作る` など）にする。
- C# のソースは UTF-8（BOM なし）、`/warnaserror` で警告0。新しいテストのファイルは `build.ps1` の Tests.exe の行に足す。
- Node は npm の依存を足さない。新しい src のファイルは `tools/build-streamdeck.cjs` の `modules` に、新しいテストのファイルは `.github/workflows/build.yml` の `node --test` の行に足す。
- 新しい通信をしない（`streamdeck/tests/build.test.cjs` の禁止の一覧を通ること）。
- 一覧の形: 正規表現 `^([01]\d|2[0-3]):[0-5]\d(?: |$)`、上限は時間3秒・標準出力4096バイト・20行（出力の最後の改行を除き `\n` で分けた数。アプリの `NowDoingScript` と同じ数え方）。
- 済みのスクリプトの上限: 10秒・4096バイト・20行（`NowDoingScriptLimits.After`）。
- 失敗の理由の文（アプリの今の文と同じ・プラグインも同じ文）: `バッチファイル（.bat・.cmd）は使えません` ／ `作業フォルダーがありません` ／ `命令の書き方が違います` ／ `起動できません（<実行ファイル>）` ／ `時間切れ（3秒）` ／ `出力が多すぎます` ／ 標準エラーの最初の空でない行（100文字まで）／ `終了コード <N>`。
- キーの文: `読み込み中` ／ `まだのことはありません`（上に `✅`）／ `キーの設定で命令と作業フォルダーを入れてください`。
- 動作: UUID `io.github.genkis3zu.aiusagemanager.reminder`、名前 `リマインダー`、説明 `今日の日誌のまだのことを1つずつ出します。押すと次へ、長押しで「まだのこと」の窓と日誌を開きます`、設定画面 `ui/reminder.html`、プラグインの `Version` は `1.6.0.0`。
- アプリの引数: `--reminder`（窓）・`--reminder-note`（日誌＋窓）。Mutex `Local\AIUsageManager.Reminder.<SID>`、前に出す合図 `Local\AIUsageManager.Reminder.Show.<SID>`（自動で戻るイベント）。
- settings.ini: `now_doing_reminder`（命令）・`now_doing_done`（命令）。作業フォルダーは `now_doing_workdir`（なければアプリのフォルダー）、日誌は `now_doing_note`。
- 時間: 長押しは 500 ミリ秒を超えたとき。キーのスクリプトは60秒ごと、時計の見回りは15秒ごと。窓の読み直しは60秒ごと。
- コミットは英語の短い題と本文。最後に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。push はしない。

## Review Focus

1. スクリプトが3秒を過ぎても終わらない → プロセスを終わらせ、次の60秒の回と重ならない（Task 2・Task 4 のテスト）。
2. 0 時をまたぐ・PC の時刻がローカル時刻であること → 時刻は PC のローカルの時計で比べ、日付が変わったら 00:00 から数える（Task 2 のテスト）。
3. Stream Deck のページの切り替えをくり返す → タイマーが増えず、消えていた間に来た時刻は戻ったときに知らせになる（Task 4 のテスト）。
4. 窓の「済み」を素早く2回押す・済みの間に60秒の読み直しが来る → 済みのスクリプトは1回だけ、読み直しは済みのあと（Task 6 のテスト）。
5. 命令か作業フォルダーの片方だけが入っている → スクリプトを動かさず、設定を求める文を出す（Task 4 のテスト）。

## ファイルの分け方

| ファイル | 受け持ち |
|---|---|
| `tests/data/reminder-list-sample.txt`・`tests/data/reminder-list-expected.json` | 一覧の形の見本と、読んだ結果の正解。プラグインとアプリの両方のテストが読む |
| `src/Reminder.cs`（新） | 一覧の形の読み取り（`ReminderList`）、引数・リンク・着手の2行（`ReminderNote`） |
| `src/ReminderForm.cs`（新） | 「まだのこと」の窓、その動き（`ReminderActions`・`ReminderListing`）、`Run` |
| `src/NowDoing.cs` | settings.ini の2つのキー |
| `src/Program.cs`・`src/TrayContext.cs` | 引数の振り分け・トレイのメニュー |
| `streamdeck/src/reminder.js`（新） | 一覧の形の読み取り・命令の分け方・スクリプトの実行・時刻が来たかの判定 |
| `streamdeck/src/render.js` | キーの絵 |
| `streamdeck/src/plugin.js`・`settings.js`・`location.js` | キーの動き |
| `streamdeck/ui/reminder.html`・`reminder.js`（新） | キーの設定画面 |
| 保管庫の `scripts/now_doing/list.py`・`done.py`（新） | 日誌の決まり（このリポジトリの外） |

進め方: Task 1 → 6 → 7（アプリ）と、Task 2 → 3 → 4 → 5（プラグイン）は、互いに見本のファイル（Task 1）だけを共有する。Task 8（保管庫）はどれとも独立。

---

### Task 1: 一覧の形の見本と、アプリの読み取り

**Files:**
- Create: `tests/data/reminder-list-sample.txt`, `tests/data/reminder-list-expected.json`, `src/Reminder.cs`, `tests/ReminderTests.cs`
- Modify: `.gitattributes`（なければ作る）, `src/NowDoing.cs:29,62-64`, `tests/Tests.cs:173`（`RunReminderTests();` を足す）, `build.ps1:10`

**Interfaces:**
- Produces:
  - `internal sealed class ReminderItem { public string Line, Time, Text; }`（`Time` は `"HH:MM"` か null）
  - `internal static class ReminderList { public static List<ReminderItem> Parse(string output); public static bool IsDue(ReminderItem item, DateTime now); }`
  - `internal static class ReminderNote { public const string Argument = "--reminder", NoteArgument = "--reminder-note", MissingList = "settings.ini に now_doing_reminder がありません"; public static string ObsidianLink(string notePath); public static string[] StartEntry(DateTime time, string text); }`
  - `NowDoingSettings.Reminder`, `NowDoingSettings.Done`（string・ないとき null）
  - テストの道具 `static string RepoFile(string relative)`（Tests.exe のフォルダーから上へたどり、リポジトリの中のファイルの場所を返す）

- [ ] **Step 1: 見本のファイルを作る**

`tests/data/reminder-list-sample.txt` を、次の行のとおりのバイトで作る（Python などで書く。2行目だけ CRLF、ほかは LF、最後も LF。`\t` はタブ1文字）:

```
08:00 🎯 打ち合わせの資料を作る
⚠️ 傘を持って出る\r
  📮 書類を出す  

9:00 一桁の時は時刻ではない
24:00 二十四時は時刻ではない
12:60 六十分は時刻ではない
21:00 
23:59 👨‍👩‍👧 家族の予定
A#1 印ではない語
#1 数字があるので印ではない
→→→→→→→→→ 九文字の記号は印ではない
07:30\tタブのあとの文
📈
```

`.gitattributes` に `tests/data/reminder-list-sample.txt -text` を足す（改行を変えさせない）。

`tests/data/reminder-list-expected.json` は、読んだ結果の正解の配列（UTF-8・BOM なし）。各要素は `line`・`time`・`text`・`mark`・`body`:

| line | time | text | mark | body |
|---|---|---|---|---|
| `08:00 🎯 打ち合わせの資料を作る` | `08:00` | `🎯 打ち合わせの資料を作る` | `🎯` | `打ち合わせの資料を作る` |
| `⚠️ 傘を持って出る` | null | `⚠️ 傘を持って出る` | `⚠️` | `傘を持って出る` |
| `📮 書類を出す` | null | `📮 書類を出す` | `📮` | `書類を出す` |
| `9:00 一桁の時は時刻ではない` | null | 同じ | null | 同じ |
| `24:00 二十四時は時刻ではない` | null | 同じ | null | 同じ |
| `12:60 六十分は時刻ではない` | null | 同じ | null | 同じ |
| `23:59 👨‍👩‍👧 家族の予定` | `23:59` | `👨‍👩‍👧 家族の予定` | `👨‍👩‍👧` | `家族の予定` |
| `A#1 印ではない語` | null | 同じ | null | 同じ |
| `#1 数字があるので印ではない` | null | 同じ | null | 同じ |
| `→→→→→→→→→ 九文字の記号は印ではない` | null | 同じ | null | 同じ |
| `07:30<タブ>タブのあとの文` | `07:30` | `タブのあとの文` | null | `タブのあとの文` |
| `📈` | null | `📈` | null | `📈` |

（`21:00 ` は文が空なので飛ばす。空の行も飛ばす。全部で12個。）

- [ ] **Step 2: 失敗するテストを書く**（`tests/ReminderTests.cs`、`RunReminderTests()` の中）

```csharp
Check("Reminder list sample parses to the expected items", () => {
    var items = ReminderList.Parse(File.ReadAllText(RepoFile(@"tests\data\reminder-list-sample.txt"), new UTF8Encoding(false)));
    var expected = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(RepoFile(@"tests\data\reminder-list-expected.json"), new UTF8Encoding(false)));
    Assert(items.Count == expected.Length);
    for (int i = 0; i < items.Count; i++) {
        var e = (Dictionary<string, object>)expected[i];
        Assert(items[i].Line == (string)e["line"] && items[i].Time == (string)e["time"] && items[i].Text == (string)e["text"]);
    }
});
Check("Reminder settings keys are read and are null when missing", () => {
    var s = NowDoingSettings.Parse("now_doing_reminder=python r.py\nnow_doing_done=python d.py\n");
    Assert(s.Reminder == "python r.py" && s.Done == "python d.py");
    var none = NowDoingSettings.Parse("");
    Assert(none.Reminder == null && none.Done == null);
});
Check("Obsidian link escapes the whole diary path", () =>
    Assert(ReminderNote.ObsidianLink(@"C:\My Notes\#1 & 日誌.md") == "obsidian://open?path=C%3A%5CMy%20Notes%5C%231%20%26%20%E6%97%A5%E8%AA%8C.md"));
Check("着手 is written as two lines with 📝 着手:", () =>
    Assert(ReminderNote.StartEntry(new DateTime(2026, 12, 1, 13, 20, 0), "🎯 資料を作る").SequenceEqual(new[] { "[13:20]", "📝 着手: 🎯 資料を作る" })));
Check("An item is due from its own minute on", () => {
    var item = new ReminderItem { Line = "08:00 x", Time = "08:00", Text = "x" };
    Assert(!ReminderList.IsDue(item, new DateTime(2026, 12, 1, 7, 59, 59)) && ReminderList.IsDue(item, new DateTime(2026, 12, 1, 8, 0, 0)));
    Assert(!ReminderList.IsDue(new ReminderItem { Line = "x", Text = "x" }, new DateTime(2026, 12, 1, 23, 0, 0)));
});
```

あわせて、`now_doing_` の行を保存で消さないことを確かめている今のテスト（`tests/NowDoingTests.cs` の settings.ini の保存のテスト）の入力に `now_doing_reminder=python r.py` を1行足し、保存のあとも残ることを確かめる。

- [ ] **Step 3: 失敗を確かめる**

Run: `.\build.ps1 -TestsOnly`
Expected: コンパイルの失敗（`ReminderList` などがない）

- [ ] **Step 4: `src/Reminder.cs` と settings の2つのキーを作る**

- `Parse`: `\r\n`・`\r` を `\n` にして分ける。各行で、`Line` = 前後の空白・タブを除いた行。制御文字（U+0000–U+001F・U+007F）を1文字ずつ空白にしてから前後の空白を除き、正規表現（Global Constraints）で時刻を見る。時刻があれば残りを Trim したものを `Text`。`Text` が空の行は飛ばす。
- `IsDue`: `Time` が null なら false。`now` の時刻（時・分）が `Time` 以上なら true。
- `ObsidianLink`: `"obsidian://open?path=" + Uri.EscapeDataString(notePath)`。
- `StartEntry`: `NowDoingNote.TwoLines(time, "着手: " + text, NowDoingNote.Mark)`。
- `NowDoingSettings.Parse` に `now_doing_reminder` → `Reminder`、`now_doing_done` → `Done`。

- [ ] **Step 5: 通ることを確かめる**

Run: `.\build.ps1 -TestsOnly`
Expected: 失敗0（`FAIL` の行がない）

- [ ] **Step 6: Commit**

```bash
git add .gitattributes tests/data src/Reminder.cs src/NowDoing.cs tests/ReminderTests.cs tests/Tests.cs tests/NowDoingTests.cs build.ps1
git commit -m "Read the reminder list format in the app, with a sample both sides test against"
```

---

### Task 2: プラグインの一覧の読み取りとスクリプトの実行（`reminder.js`）

**Files:**
- Create: `streamdeck/src/reminder.js`, `streamdeck/tests/reminder.test.cjs`
- Modify: `tools/build-streamdeck.cjs:11-14`（`['./reminder', 'streamdeck/src/reminder.js']`）, `.github/workflows/build.yml`（`node --test` の行に `streamdeck/tests/reminder.test.cjs`）

**Interfaces:**
- Consumes: Task 1 の見本と正解のファイル
- Produces（`module.exports`）:
  - `REMINDER_TIMEOUT_MS = 3000`, `REMINDER_MAX_BYTES = 4096`, `REMINDER_MAX_LINES = 20`
  - `parseList(output: string) -> Array<{ line: string, time: string|null, text: string, mark: string|null, body: string }>`
  - `splitCommand(command: string) -> string[] | null`（`NowDoingCommand.Split` と同じ決まり）
  - `validWorkdir(path: string) -> boolean`（`^[a-z]:[\\/]`（大文字小文字を問わない）か `^\\\\[^\\]+\\`）
  - `normalizeReminderSettings(raw) -> { command: string, workdir: string }`（文字列でなければ `''`、前後の空白を除く、命令が1024文字を超えたら `''`）
  - `runReminderScript(settings: { command, workdir }, deps: { spawn, isDirectory: (path) => boolean, timers: { setTimeout, clearTimeout } }) -> Promise<{ ok: true, items } | { ok: false, reason: string }>`（reject しない）
  - `crossed(items, fromMs: number, toMs: number) -> item | null`
  - `keepShown(oldItems, oldIndex: number, newItems) -> number`

- [ ] **Step 1: 失敗するテストを書く**（`streamdeck/tests/reminder.test.cjs`）

偽の `spawn` は `{ stdout, stderr }`（EventEmitter）と `kill()` と `once/on` を持つ子を返し、呼ばれた `(file, args, options)` を残す。偽の `timers` は `setTimeout` を記録して手で呼べるもの。

```js
test('the shared sample parses to the expected items', () => {
  const root = path.resolve(__dirname, '..', '..');
  const sample = fs.readFileSync(path.join(root, 'tests', 'data', 'reminder-list-sample.txt'), 'utf8');
  const expected = JSON.parse(fs.readFileSync(path.join(root, 'tests', 'data', 'reminder-list-expected.json'), 'utf8'));
  assert.deepEqual(parseList(sample), expected);
});
test('commands split like the app', () => {
  assert.deepEqual(splitCommand('python -X utf8 "C:\\My Notes\\after.py"'), ['python', '-X', 'utf8', 'C:\\My Notes\\after.py']);
  assert.deepEqual(splitCommand('C:\\x\\a.exe'), ['C:\\x\\a.exe']);
  assert.deepEqual(splitCommand('\t"C:\\Program Files\\py.exe"\t-3  x '), ['C:\\Program Files\\py.exe', '-3', 'x']);
  for (const bad of ['  ', '', null, '"a b']) assert.equal(splitCommand(bad), null);
});
test('runs without a shell, hidden, in the work folder, with nothing added', async () => { /* spawn が ('python', ['-X','utf8','C:\\My Notes\\r.py'], { shell: false, windowsHide: true, cwd: 'C:\\Notes', stdio: ['ignore','pipe','pipe'] }) で呼ばれる */ });
test('.bat and .cmd are refused before anything starts', async () => { /* reason 'バッチファイル（.bat・.cmd）は使えません'、spawn は呼ばれない（'x.BAT' も） */ });
test('a missing or relative work folder is refused', async () => { /* 'notes'・存在しない 'C:\\None' → '作業フォルダーがありません' */ });
test('an open quote is refused', async () => { /* '命令の書き方が違います' */ });
test('a program that cannot start', async () => { /* 子が 'error' を出す・spawn が投げる → '起動できません（python）' */ });
test('a script still running after 3 seconds is ended', async () => { /* 3000 の setTimeout を呼ぶ → kill が呼ばれ、'時間切れ（3秒）' */ });
test('more than 4096 bytes or 20 lines fails and the output is not used', async () => { /* 4097 バイト → kill・'出力が多すぎます'。21行 → '出力が多すぎます'。20行と最後の改行 → ok */ });
test('a failed exit gives the first error line, at most 100 characters, or the exit code', async () => { /* stderr '\n  今日の日誌がまだありません\n2行目' と終了コード 1 → reason '今日の日誌がまだありません'。stderr が空 → '終了コード 1'。101文字の行 → 100文字 */ });
test('exit 0 gives the items, and empty output gives none', async () => { /* ok:true, items の長さ 2 と 0 */ });
test('crossed picks the latest time passed between two moments on the local clock', () => {
  const items = parseList('07:30 a\n08:00 b\n08:00 c\nd\n21:00 e\n00:00 f');
  const at = (h, m, s = 0, day = 1) => new Date(2026, 11, day, h, m, s).getTime();
  assert.equal(crossed(items, at(7, 29, 50), at(7, 30, 5)).text, 'a');
  assert.equal(crossed(items, at(7, 0), at(8, 10)).text, 'b');           // 同じ時刻なら一覧の先のもの
  assert.equal(crossed(items, at(8, 0, 0), at(8, 0, 10)), null);         // その時刻ちょうどから数え始めたら、もう過ぎている
  assert.equal(crossed(items, at(23, 59, 0), at(0, 0, 30, 2)).text, 'f'); // 日付が変わったら 00:00 から
  assert.equal(crossed(items, at(9, 0), at(9, 0)), null);
});
test('keepShown keeps the same line, else the same position, else the last', () => {
  const a = parseList('x\ny\nz'), b = parseList('w\ny\nz'), c = parseList('p');
  assert.equal(keepShown(a, 1, b), 1); assert.equal(keepShown(a, 0, b), 0); assert.equal(keepShown(a, 2, c), 0);
  assert.equal(keepShown(a, 1, parseList('y\nq')), 0); assert.equal(keepShown(a, 0, []), 0);
});
```

- [ ] **Step 2: 失敗を確かめる**

Run: `node --test streamdeck/tests/reminder.test.cjs`
Expected: FAIL（`Cannot find module '../src/reminder'`）

- [ ] **Step 3: `streamdeck/src/reminder.js` を作る**

- `parseList`: Task 1 の `Parse` と同じ決まり。そのうえで印: `text` の最初の半角空白までの語が `/^[^\p{L}\p{N}]+$/u` に合い、長さ（`.length`）が1〜8で、後ろに空でない文があれば `mark`、`body` は残りを trim したもの。そうでなければ `mark: null`, `body: text`。
- `runReminderScript`: 設定の確かめ（命令の分け方 → `.bat`/`.cmd` → 作業フォルダー）を、起動より前に行う。`spawn(words[0], words.slice(1), { shell: false, windowsHide: true, cwd, stdio: ['ignore', 'pipe', 'pipe'] })`。標準出力が4096バイトを超えたら kill して失敗。標準エラーは4096バイトまで残す。`close` で、標準出力を UTF-8 で読み、`\r\n`・`\r` を `\n` にし、最後の改行を除き、行の数（Global Constraints）を見る。終わりの判定は1回だけ（時間切れ・`error`・`close` のどれが先でも）。
- `crossed`: `toMs` のローカルの日付で、各項目の時刻をその日の時刻にする。`fromMs` が別の日なら、`from` をその日の 00:00 の1ミリ秒前にする。`from < 時刻 <= to` の項目のうち、時刻のいちばん遅いもの（同じなら一覧の先）。
- `keepShown`: 古い一覧の `oldIndex` の `line` と `time` が同じ項目が新しい一覧にあればその番目。なければ `Math.min(oldIndex, newItems.length - 1)`（0件なら 0）。

- [ ] **Step 4: 通ることを確かめる**

Run: `node --test streamdeck/tests/reminder.test.cjs`
Expected: すべて pass

- [ ] **Step 5: Commit**

```bash
git add streamdeck/src/reminder.js streamdeck/tests/reminder.test.cjs tools/build-streamdeck.cjs .github/workflows/build.yml
git commit -m "Run the reminder script from the Stream Deck plugin and read its list"
```

---

### Task 3: キーの絵（`render.js`）

**Files:**
- Modify: `streamdeck/src/render.js`, `streamdeck/tests/render.test.cjs`

**Interfaces:**
- Consumes: Task 2 の項目 `{ line, time, text, mark, body }`
- Produces:
  - `reminderView(state: { status: 'loading'|'unset'|'failed'|'ready', items: Item[], index: number, reason: string, alert: boolean }) -> { title: '', kind: 'reminder', message: '', caption: '', tone, bars: [], head: string, time: string, icon: string, text: string }`
    - ready で項目あり: `head` = `(mark ? mark + ' ' : '') + (index + 1) + '/' + items.length`、`time` = 項目の時刻か `''`、`text` = `body`、`tone` = alert なら `'warning'`、でなければ `'normal'`
    - ready で0件: `icon: '✅'`, `text: 'まだのことはありません'`, `tone: 'muted'`
    - failed: `text` = reason、unset: `text` = `'キーの設定で命令と作業フォルダーを入れてください'`、loading: `text` = `'読み込み中'`（いずれも `tone: 'muted'`）
  - `renderKey` が `kind: 'reminder'` を描く。module.exports に `reminderView` を足す。

- [ ] **Step 1: 失敗するテストを書く**

```js
const item = (line) => require('../src/reminder').parseList(line)[0];
test('a reminder item shows its mark, position, time and text', () => {
  const svg = renderKey(reminderView({ status: 'ready', items: [item('08:00 🎯 打ち合わせの資料を作る'), item('b')], index: 0, reason: '', alert: false }), { palette: 'green' });
  assert.ok(svg.includes('🎯 1/2') && svg.includes('08:00') && svg.includes('打ち合わせ'));
});
test('long text wraps to three lines and ends with …', () => { /* 40文字の文 → 文の <text> が3つ、最後が '…' で終わる */ });
test('an item whose time came has the warning color and a frame', () => { /* alert:true → green の warning '#f5c24c' が stroke に出る。alert:false では出ない */ });
test('no items, a failure, no settings and loading say so', () => { /* 'まだのことはありません' と '✅'、reason の文、設定の文、'読み込み中' */ });
test('reminder text is escaped', () => { /* body 'a < b & "c"' → '&lt;'・'&amp;'・'&quot;' */ });
test('cutting a long text never splits an emoji', () => { /* '🎯'.repeat(40) → /[\uD800-\uDBFF](?![\uDC00-\uDFFF])/ に合わない */ });
```

- [ ] **Step 2: 失敗を確かめる**

Run: `node --test streamdeck/tests/render.test.cjs`
Expected: FAIL（`reminderView is not a function`）

- [ ] **Step 3: `reminderView` と描き方を作る**

上の行は `head` を左（13px・muted、alert のときは warning）、`time` を右（13px）。`icon` があれば中央に大きく。文は15px、幅 120px（`120 / 15` em）で3行まで折り返す。折り返しは今の `wrap`（2行まで）を3行に広げた `wrapLines(value, maxEm, maxLines)` を足して使い、最後の行は `fitWidth` で `…` にする（`Array.from` で切るので絵文字の途中では切れない）。alert のときは枠（`rect` の stroke・warning・太さ4）。

- [ ] **Step 4: 通ることを確かめる**

Run: `node --test streamdeck/tests/render.test.cjs`
Expected: すべて pass

- [ ] **Step 5: Commit**

```bash
git add streamdeck/src/render.js streamdeck/tests/render.test.cjs
git commit -m "Draw the reminder key: mark, position, time and up to three lines of text"
```

---

### Task 4: キーの動き（`plugin.js`・`settings.js`・`location.js`）

**Files:**
- Modify: `streamdeck/src/plugin.js`, `streamdeck/src/settings.js`, `streamdeck/src/location.js`, `streamdeck/tests/plugin.test.cjs`, `streamdeck/tests/location.test.cjs`

**Interfaces:**
- Consumes: Task 2 の `runReminderScript`・`normalizeReminderSettings`・`crossed`・`keepShown`、Task 3 の `reminderView`
- Produces:
  - `settings.js`: `REMINDER_ACTION = PLUGIN + '.reminder'`
  - `location.js`: `REMINDER_NOTE = '--reminder-note'`（`APP_ARGUMENTS` に入れ、export する）
  - `createPlugin({ ..., runReminder })`: `runReminder(settings) -> Promise<result>`（Task 2 の結果の形）。`main()` では `runReminderScript(settings, { spawn: childProcess.spawn, isDirectory, timers: { setTimeout, clearTimeout } })` を渡す。
  - `plugin.js` の定数 `REMINDER_RUN_MS = 60000`, `REMINDER_CLOCK_MS = 15000`

キーごとの状態（`context` ごと・プラグインが動いている間は willDisappear のあとも残す）: `settings`, `items`（null は「まだ一度も受け取っていない」）, `index`, `alert`（知らせの色の項目の `line`、なければ null）, `failures`, `reason`, `lastSeen`（前に見た時刻）, `running`。表示中のキーだけがタイマー（60秒と15秒の2つ）を持つ。

- [ ] **Step 1: 失敗するテストを書く**（`plugin.test.cjs`。`harness` に `runReminder` と始めの時刻 `start` の引数を足す。`runReminder` の偽物は、呼ばれた設定を残し、テストが決めた結果を順に返す。時刻はローカルの `new Date(2026, 11, 1, h, m).getTime()` で決める）

テストの名前と確かめること:
- `a reminder key runs its script when it appears and shows the first item` — 設定 `{ command: 'python r.py', workdir: 'C:\\Notes' }` で appear → `runReminder` が1回、その設定で呼ばれ、絵に1つ目の文
- `the reminder key does not read the tray app or start it` — `reads() === 0`、`launches` が空
- `the script runs again every 60 s and after a short press, one run at a time` — 60000 と 15000 の interval がある。60000 を呼ぶと2回目。結果が返る前にもう一度呼んでも増えない。短く押すと（結果のあとで）もう1回
- `a short press shows the next item and wraps around` — 3件で押すたびに 2/3 → 3/3 → 1/3
- `a new list keeps the item on show` — 2つ目を出しているときに先頭に1件増えた一覧が来ると、同じ文（3/4）を出す
- `a long press starts the app with --reminder-note and shows ✓; without the app it says アプリの場所を設定` — `launchArgs` が `[['--reminder-note']]`、`ok` が出る。未接続や起動中でも同じで、トレイは起動しない。`resolve` が null → alert と `アプリの場所を設定`
- `missing settings show the request and run nothing; new settings run at once` — 命令だけ・作業フォルダーだけ・両方なし → `runReminder` は呼ばれず `キーの設定で命令と作業フォルダーを入れてください`。`didReceiveSettings` で両方入ると、すぐ1回
- `when an item's time comes the key switches to it in the warning color` — 07:29 に appear（一覧 `07:30 a`・`b`、`b` を出す）→ 07:30:10 にして 15000 を呼ぶ → `a` を warning で出す。短く押すと色がやめる。一覧から `a` が消えても色がやめる
- `items whose time passed before the key first appeared do not switch it` — 08:10 に appear（`08:00 a`）→ 15000 を呼んでも切り替わらない
- `an item that joins the list after its time does not switch the key` — 10:00 に appear（`b` だけ）→ 10:05 の一覧に `09:00 a` が入る → 15000 を呼んでも切り替わらない
- `a key that goes away and comes back counts from where it stopped` — 20:59 に appear（`21:00 r` を含む）→ willDisappear → 21:05 にして appear → 15000 を呼ぶ前でも、受け取った一覧で `r` が知らせになる（appear のときに時計を見る）
- `timers stop when the key goes away and are not doubled when it comes back` — appear・disappear を3回 → 生きている interval（cleared でないもの）は2つだけ
- `one failure keeps the previous list; two in a row show the reason; with no list the first failure shows` — ok → fail（前の文のまま・15秒の見回りも前の一覧で動く）→ fail（理由）→ ok（出していた文に戻る）。最初から fail → 1回目で理由
- `polling of the tray app stops when only いまやってること and reminder keys are left` — 今の `polling stops when only いまやってること keys are left` と同じ形で、リマインダーのキーを足す

`location.test.cjs`: `APP_ARGUMENTS` に当たる `launchApp(file, spawn, ['--reminder-note'])` が通り、`['--reminder-note', 'x']` は断られる。

- [ ] **Step 2: 失敗を確かめる**

Run: `node --test streamdeck/tests/plugin.test.cjs streamdeck/tests/location.test.cjs`
Expected: FAIL（リマインダーのキーが何も描かない・`--reminder-note` が断られる）

- [ ] **Step 3: 作る**

- `willAppear`（`REMINDER_ACTION`）: `keys` に `{ reminder: true, title: '', settings: STATUS_SETTINGS, ... }` を入れ、状態を（なければ `lastSeen = now()` で）作る。描いてから、60秒と15秒のタイマーを始め、スクリプトを動かし、時計を見る。トレイのパイプの interval は始めない。
- 時計を見る: `crossed(items, lastSeen, now())` が項目を返したら `index` をその項目、`alert` をその `line` にする。そのあと `lastSeen = now()`。
- スクリプトの結果: ok なら `failures = 0`、`index = keepShown(...)`、`alert` の行がなければ `alert = null`、続けて時計を見る。失敗なら `failures++`、`items` があり `failures < 2` なら何も変えない。そうでなければ理由を出す（`items` は残す）。
- `willDisappear`: リマインダーのキーのタイマーを止める（状態は残す）。トレイの interval を止める条件を `!k.nowDoing && !k.reminder` にする。
- `didReceiveSettings`: `normalizeReminderSettings` で入れ直し、両方あればすぐ動かす。
- `press`: リマインダーのキーは `key.nowDoing` の分岐の直後に扱う。短く: 項目があれば `index = (index + 1) % n`、`alert = null`、描いてから裏で動かす。長く: `launchApp(file, [location.REMINDER_NOTE])` → `showOk`、だめなら `showNotice`。
- 描く: `reminderView({ status, items, index, reason, alert: alert !== null && items[index].line === alert })`。`status` は、設定がなければ `'unset'`、`reason` を出す場合は `'failed'`、`items` が null なら `'loading'`、ほかは `'ready'`。

- [ ] **Step 4: 通ることを確かめる**

Run: `node --test streamdeck/tests/plugin.test.cjs streamdeck/tests/location.test.cjs streamdeck/tests/reminder.test.cjs streamdeck/tests/render.test.cjs`
Expected: すべて pass

- [ ] **Step 5: Commit**

```bash
git add streamdeck/src/plugin.js streamdeck/src/settings.js streamdeck/src/location.js streamdeck/tests/plugin.test.cjs streamdeck/tests/location.test.cjs
git commit -m "Show the reminder key's items one by one, switch to an item when its time comes, and open the app on a long press"
```

---

### Task 5: 動作の登録・キーの設定画面・パッケージ・案内

**Files:**
- Create: `streamdeck/ui/reminder.html`, `streamdeck/ui/reminder.js`
- Modify: `streamdeck/manifest.json`, `tools/build-streamdeck.cjs:29`（コピーするファイルに2つ足す）, `tools/package-streamdeck.ps1:14`（許す一覧に2つ足す）, `streamdeck/tests/build.test.cjs`, `docs/streamdeck-guide.md`, `docs/privacy.md`

**Interfaces:**
- Consumes: Task 4 の `REMINDER_ACTION`
- Produces: 設定画面が保存する `{ command: string, workdir: string }`（キーごとの `setSettings`）

- [ ] **Step 1: 失敗するテストを書く**（`build.test.cjs`）

- `FILES` に `'ui/reminder.html'`, `'ui/reminder.js'` を足す。
- manifest のテスト: `Version` が `'1.6.0.0'`。動作の並びの最後に `[REMINDER_ACTION, 'リマインダー']`。最後の動作の `Tooltip` が Global Constraints の説明と同じ。`PropertyInspectorPath` は、リマインダーが `'ui/reminder.html'`、AIの状況・対応待ち・いまやってることが undefined、ほかが `'ui/settings.html'`。
- 新しいテスト `the reminder settings panel loads nothing external and checks the work folder`: `reminder.html`・`reminder.js` に `https?://` がない。`reminder.js` に `'フルパスを入力してください'` と `'命令は1024文字までです'` がある。

- [ ] **Step 2: 失敗を確かめる**

Run: `node --test streamdeck/tests/build.test.cjs`
Expected: FAIL（ファイルの一覧と Version が違う）

- [ ] **Step 3: 作る**

- `manifest.json` に動作を足す（Controllers・Icon・States などは今の動作と同じ。`PropertyInspectorPath: "ui/reminder.html"`）。`Version` を `1.6.0.0`。
- `ui/reminder.html`・`ui/reminder.js`: 今の `settings.html`・`settings.js` と同じ見た目・同じつなぎ方。欄は「命令」（`id="command"`）と「作業フォルダー」（`id="workdir"`）。説明の文: 「まだのことを1行に1つ出す命令です。例: python -X utf8 scripts\remind.py」「スクリプトを動かすフォルダーです。例: C:\Notes」。変えたら `setSettings`。作業フォルダーが空でなく `validWorkdir` と同じ形でないときは保存せず「フルパスを入力してください」、命令が1024文字を超えるときは保存せず「命令は1024文字までです」。
- `build-streamdeck.cjs` と `package-streamdeck.ps1` に `ui/reminder.html`・`ui/reminder.js` を足す。
- `docs/streamdeck-guide.md` に「リマインダー」の節: 何をするキーか、設定画面の2つの欄、一覧の形（時刻・印・上限・失敗）、押す・長押し・時刻が来たとき、スクリプトの例（一般的な例だけ）、Python が見つからないときは命令にフルパスを書くこと。
- `docs/privacy.md`: プラグインがキーの設定の命令を動かすこと（シェルなし・3秒まで）、キーに出す文は Stream Deck の前にいる人に見えること、文はメモリの中だけでファイルに残さないこと、命令と作業フォルダーは Stream Deck のキーの設定に残ること。

- [ ] **Step 4: 通ることを確かめる**

Run: `node --test streamdeck/tests/pipe.test.cjs streamdeck/tests/render.test.cjs streamdeck/tests/location.test.cjs streamdeck/tests/streamdeck.test.cjs streamdeck/tests/plugin.test.cjs streamdeck/tests/reminder.test.cjs streamdeck/tests/build.test.cjs` のあと `.\tools\package-streamdeck.ps1`
Expected: すべて pass、パッケージができる

- [ ] **Step 5: Commit**

```bash
git add streamdeck/manifest.json streamdeck/ui/reminder.html streamdeck/ui/reminder.js tools/build-streamdeck.cjs tools/package-streamdeck.ps1 streamdeck/tests/build.test.cjs docs/streamdeck-guide.md docs/privacy.md
git commit -m "Register the reminder key with its own settings panel, package it, and document it"
```

---

### Task 6: アプリの「まだのこと」の窓

**Files:**
- Create: `src/ReminderForm.cs`
- Modify: `tests/UiTests.cs`, `tests/ReminderTests.cs`

**Interfaces:**
- Consumes: Task 1 の `ReminderList`・`ReminderItem`・`ReminderNote`・`NowDoingSettings.Reminder/Done`、今の `NowDoingScript.RunAsync`・`NowDoingScriptLimits.List/After`・`NowDoingNote.WriteEntry/NotePath/Message/BackupPath/OpenLink`・`ThemePalette`
- Produces:
  - `internal sealed class ReminderListing { public DateTime Date; public string Note; public NowDoingFailure Failure; public NowDoingScriptResult Result; public List<ReminderItem> Items = new List<ReminderItem>(); }`
  - `internal sealed class ReminderActions { public Func<CancellationToken, Task<ReminderListing>> List; public Func<string, NowDoingFailure> Start; public Func<string, string, Task<NowDoingScriptResult>> Done; public Func<NowDoingFailure, string> Describe; public Func<string, bool> OpenNote; public Func<DateTime> Now = () => DateTime.Now; public string Problem; public int RefreshMs = 60000; }`（`Start(text)`、`Done(note, line)`、`OpenNote(note)`。`Done` は `now_doing_done` がないとき null）
  - `internal sealed class ReminderForm : Form`: `public ReminderForm(ReminderActions actions, ThemePalette palette)`、テストが読む `public IList<ReminderItem> Items`, `public string Status`, `public bool StatusIsFailure`, `public IList<Button> StartButtons`, `public IList<Button> DoneButtons`, `public bool Busy`、定数 `NoItems = "まだのことはありません"`, `Written = "日誌に書きました"`, `DateChanged = "日付が変わりました。一覧を読み直します"`
  - `internal static ReminderActions Build(NowDoingSettings settings, string backup, string appFolder, Func<DateTime> now)`

- [ ] **Step 1: 失敗するテストを書く**

`tests/ReminderTests.cs`（Tests.exe・偽の settings.ini と日誌を一時フォルダーに作り、命令は `NowDoingActionTests` と同じ Tests.exe の `--child args` で引数をそのまま返させる）:
- `Reminder actions pass --note and --item as single arguments` — `Done(note, "08:00 🎯 \"a b\"")` の出力が `["--note", note, "--item", "08:00 🎯 \"a b\""]` の JSON
- `Reminder list runs the script with --note for today's diary` — `List` の結果の `Note` が今日の日誌、`Result.Ok`、子が受け取った引数が `["--note", note]`
- `Reminder list does not run the script when today's diary is missing` — `Failure == NowDoingFailure.NoNote`、`Result == null`
- `Without now_doing_reminder there is no list and a problem to show` — `List == null`、`Problem == ReminderNote.MissingList`。`now_doing_done` がなければ `Done == null`

`tests/UiTests.cs` に `CheckReminderWindow()`（偽の `ReminderActions` で窓を作る。今の `CheckNowDoingTodo` と同じ形）:
- 行が一覧のとおり（`Items` の `Line` の並び）、`StartButtons`・`DoneButtons` が行の数
- `Done == null` → `DoneButtons.Count == 0`
- 「着手」→ `Start` が項目の `Text`（時刻なし）で1回、`Status == ReminderForm.Written`、`List` がもう一度呼ばれる
- 「済み」→ `Done` が `(listing.Note, item.Line)` で1回。返る前は `Busy` で、ほかの行のボタンもすべて `Enabled == false`、もう一度押しても `Done` は増えない、`Close()` しても開いたまま、`RefreshMs` が来ても `List` は増えない。成功で `Status` が出力の1行目、`List` がもう一度
- 「済み」の失敗 → `StatusIsFailure` と理由、`List` は呼ばれない
- 一覧の失敗 → 行なしで理由、0件 → `Status == NoItems`、`Problem` あり → その文
- `Now` が一覧の日の次の日を返す → 「着手」で `Start` は呼ばれず `Status == DateChanged`、`List` がもう一度
- 20件 → 20行あり、窓の高さが画面の作業領域を超えない
- 明るい・暗いの画像を今のテストと同じく保存する（`reminder-light.png`・`reminder-dark.png`）

- [ ] **Step 2: 失敗を確かめる**

Run: `.\build.ps1 -NoPublish`
Expected: コンパイルの失敗（`ReminderForm` などがない）

- [ ] **Step 3: 作る**

- `Build`: `workdir` は `now_doing_workdir`（なければ `appFolder`）。`List` は、呼ばれるたびに `now()` の日で `NowDoingNote.NotePath(settings.Note, day)` を作る（設定がない・形が違う → `Failure` に `NoSetting`/`BadSetting`、ファイルがない → `NoNote`、どれもスクリプトは動かさない）。あれば `NowDoingScript.RunAsync(settings.Reminder, { "--note", note }, workdir, NowDoingScriptLimits.List, token)` を動かし、成功なら `ReminderList.Parse(Output)`。`Start` は `NowDoingNote.WriteEntry(settings, now(), ReminderNote.StartEntry(now(), text), backup)`。`Done` は `RunAsync(settings.Done, { "--note", note, "--item", line }, workdir, NowDoingScriptLimits.After, CancellationToken.None)`。`OpenNote` は、ファイルがあれば `NowDoingNote.OpenLink(ReminderNote.ObsidianLink(note))`。
- 窓: 見た目はいまやってることの窓と同じ（`FormBorderStyle.None`・`palette.Surface`・角の丸み・ドラッグで動く）。`TopMost = false`。上の行・項目の行（時刻・文・「着手」・「済み」）・下の行（状態の文・「日誌を開く」・「閉じる」）。時刻が来た項目（`ReminderList.IsDue(item, actions.Now())`）の時刻は `palette` の警告の色。行の文が入りきらなければ `…` とツールチップで全文。行は縦にスクロールできる入れ物に入れ、窓の高さは作業領域まで。Esc で閉じる（`Busy` のときは閉じない）。
- 読み直し: 開いたとき・着手と済みのあと・`RefreshMs` ごと（`Busy` の間は飛ばし、終わったら読み直す）。閉じたら動いている一覧のスクリプトを止める（`CancellationTokenSource`）。
- 状態の文: `Failure` は `actions.Describe`、`Result` の失敗は `Reason`。

- [ ] **Step 4: 通ることを確かめる**

Run: `.\build.ps1 -NoPublish`
Expected: Tests.exe と UiTests の失敗0、`Built ...AIUsageManager.exe`

- [ ] **Step 5: Commit**

```bash
git add src/ReminderForm.cs tests/UiTests.cs tests/ReminderTests.cs
git commit -m "Add the まだのこと window with 着手 and 済み"
```

---

### Task 7: 起動の引数・窓を1つにする・トレイのメニュー

**Files:**
- Modify: `src/Program.cs:41`, `src/ReminderForm.cs`（`Run`）, `src/TrayContext.cs`, `tests/UiTests.cs`, `docs/streamdeck-guide.md`（settings.ini の2つのキー）

**Interfaces:**
- Consumes: Task 1 の `ReminderNote.Argument/NoteArgument`、Task 6 の `ReminderForm`・`Build`
- Produces:
  - `public static void Run(bool openNote)`（`ReminderForm`）
  - `internal static string MutexName(string sid)` → `"Local\\AIUsageManager.Reminder." + sid`、`internal static string ShowEventName(string sid)` → `"Local\\AIUsageManager.Reminder.Show." + sid`

- [ ] **Step 1: 失敗するテストを書く**（`tests/UiTests.cs`）

- `The tray menu has まだのこと only when now_doing_reminder is set` — `nowDoing: NowDoingSettings.Parse("now_doing_reminder=python r.py\n")` の `TrayContext` のメニュー（今のテストと同じく反射で `menu` を読む）に `まだのこと` があり、`NowDoingSettings.Parse("")` ではない
- `Reminder names are per user` — `MutexName("S-1")`・`ShowEventName("S-1")` が上の文字列

- [ ] **Step 2: 失敗を確かめる**

Run: `.\build.ps1 -NoPublish`
Expected: FAIL（メニューにない・名前の関数がない）

- [ ] **Step 3: 作る**

- `Program.Main`: `--now-doing` の行の次に `if(args.Length==1&&(args[0]==ReminderNote.Argument||args[0]==ReminderNote.NoteArgument)){ReminderForm.Run(args[0]==ReminderNote.NoteArgument);return;}`。
- `Run(openNote)`: SID を取り、Mutex を取る。取れなければ: `openNote` なら日誌を開き（settings.ini を読み、今日の日誌があれば `OpenNote`）、`AllowSetForegroundWindow(-1)` を呼んでから合図のイベントを `Set()` して終わる。取れたら: `openNote` なら先に日誌を開き、窓を作って `Application.Run`。窓は合図のイベントを `ThreadPool.RegisterWaitForSingleObject` で待ち、来たら UI のスレッドで `ForegroundWindow.Bring(Handle, false)`。窓が開いたときも同じく前に出す。いまやってることの窓と同じく、テーマは `ThemeSettings.Default()` と `ThemePalette.Resolve`、控えは `NowDoingNote.BackupPath(localAppData)`（`now-doing-last.md` を共有する）。
- `TrayContext`: `nowDoing` に `Reminder` があるときだけ、「使用量を表示」「更新」の下に「まだのこと」を足す。押すと `OpenNowDoing` と同じやり方で `Application.ExecutablePath` を `ReminderNote.Argument` で起動し、`AllowSetForegroundWindow(process.Id)`。開けなければ「まだのこと」「窓を開けませんでした。」の通知。
- `docs/streamdeck-guide.md` の「リマインダー」の節に、settings.ini の `now_doing_reminder`・`now_doing_done` と、トレイのメニューから開けることを足す。

- [ ] **Step 4: 通ることを確かめる**

Run: `.\build.ps1 -NoPublish`
Expected: 失敗0

- [ ] **Step 5: Commit**

```bash
git add src/Program.cs src/ReminderForm.cs src/TrayContext.cs tests/UiTests.cs docs/streamdeck-guide.md
git commit -m "Open the まだのこと window from --reminder, the key's long press and the tray menu, one window at a time"
```

---

### Task 8: 保管庫のスクリプト（`list.py --reminder`・`done.py`）

日誌の決まりの正本は、保管庫の側の仕様（保管庫の `claudedocs/plans/2026-12-01-リマインダーキー vault側の仕様.md`）。何を出すか・時刻・済みの印の付け方・テストの一覧は、そこに書いてある（日誌の中身を含むので、このリポジトリには書かない）。保管庫の場所は、この PC の settings.ini の `now_doing_workdir`。保管庫の `scripts/now_doing/` は Git で扱っていないので、コミットしない（第2版のスクリプトと同じ）。

**Files（保管庫の中）:**
- Modify: `scripts/now_doing/list.py`, `scripts/tests/test_now_doing.py`
- Create: `scripts/now_doing/done.py`

**Interfaces:**
- Produces:
  - `list.py --reminder`（`--note` は省略できる）: 一覧の形（Global Constraints）で、最大20行
  - `done.py --note <日誌> --item <行>`: 成功は終了コード 0 と一言、失敗は終了コード 1 と理由（Task 6 の窓がそのまま出す）

- [ ] **Step 1: 保管庫の仕様の「5. テスト」の項目を、失敗するテストとして書く**
- [ ] **Step 2: 失敗を確かめる** — Run: `python -m pytest scripts/tests/test_now_doing.py -q`（保管庫で）／ Expected: 新しいテストが FAIL
- [ ] **Step 3: 保管庫の仕様の 1.・2. のとおりに作る**（`done.py` は `list.py --reminder` と同じ一覧を作り直し、`--item` と同じ行の項目を直す）
- [ ] **Step 4: 通ることを確かめる** — Run: 同じ ／ Expected: すべて pass（今のテストを含む）
- [ ] **Step 5: 今日の日誌で試す（書き換えない）** — Run: `python -X utf8 scripts/now_doing/list.py --reminder`（保管庫で）／ Expected: 今日のまだのことが時刻つきで出て、日誌の更新時刻は変わらない

---

## 全部のあと

- `.\build.ps1 -NoPublish` と、CI と同じ `node --test streamdeck/tests/*.test.cjs`（`build.yml` の並び）、`.\tools\package-streamdeck.ps1` が通ること。
- 実機での確認（設計書の「実機での確認」）は、マージして入れ替えたあと、利用者と一緒に行う。そのとき、保管庫の仕様の 3.（settings.ini・キーの設定画面）を入れる。
