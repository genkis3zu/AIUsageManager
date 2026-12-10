# Antigravity の行 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** トレイの一覧に、公式CLIから取った Antigravity の使用量を4つ目の行として出す。

**Architecture:** 新しい `src/Antigravity.cs` が `agy` の場所を探し、動かし、JSON を `ServiceUsage` にする。`TrayContext` がほかの3サービスを表示したあとで行を足す。`UsageService`・共有データ・ウィジェットは変えない。

**Tech Stack:** C# 5 / .NET Framework 4.8 WinForms（`build.ps1` の csc）。

**Spec:** `docs/superpowers/specs/2026-12-10-antigravity-row-design.md`

## Global Constraints

- 公開リポジトリ。利用者の実際の値・場所・名前をコード・テスト・文書・コミットに書かない。
- `/warnaserror`。新しいテストのファイルは `build.ps1` の Tests.exe の行に足す。
- `build.ps1` は単独で、コミットしてから、失敗の確認と成功の確認の2回だけ動かす。
- CLI の引数は `--log-file NUL usage --json`。CLI のエラー文を画面に出さない。
- 導入済みのプラグインのため、`UsageSnapshot` と `WidgetCards` は3サービスのまま。

## Review Focus

1. 残りの割合が返らない枠 → 0% や 100% と出さず「未取得」（Task 1）。
2. `agy` が失敗・時間切れ・例外 → ほかの3サービスの表示は消えず、前の値が残る（Task 1・2）。
3. `agy` をあとから入れる・消す → アプリを起動し直さなくても行が出る・消える（Task 1・2）。
4. Google がグループ名や枠の種類を増やす → 知らない枠は読み飛ばし、知らないグループは安全な文字だけで出す（Task 1）。
5. 更新を続けて押す → `agy` を重ねて動かさない（Task 1）。

### Task 1: 取得と解釈

**Files:** Create `src/Antigravity.cs`, `tests/AntigravityTests.cs`; Modify `src/Models.cs`, `tests/Tests.cs`, `build.ps1`

**Interfaces (Produces):**
- `UsageWindow.Grouped(UsageSpan span, string group, double? percent, DateTimeOffset? resetsAt)`、`UsageWindow.Group`、`UsageWindow.SpanLabel`（`5時間`／`週`）。`Label` は `5時間（Gemini）`。
- `public sealed class AntigravityUsage`: `public AntigravityUsage()`、`public Task<ServiceUsage> FetchAsync(CancellationToken cancellation, bool manual)`（CLI がなければ `null`、例外を投げない）、`internal AntigravityUsage(Func<string> find, Func<string, CancellationToken, Task<NowDoingScriptResult>> run, Func<DateTimeOffset> clock)`、`internal static string Find(string localAppData, string searchPath)`、`internal static ServiceUsage Parse(string json, DateTimeOffset at)`（使えなければ `null`）、`internal static readonly string[] Arguments`。

- [ ] 型だけ（中身は失敗する）と `tests/AntigravityTests.cs` を書き、`build.ps1 -TestsOnly` で失敗することを確かめる。
- [ ] 実装する。

### Task 2: トレイの行

**Files:** Modify `src/PopupForm.cs`, `src/TrayContext.cs`, `src/Artwork.cs`, `src/Models.cs`, `tests/UiTests.cs`, `tests/Diagnostics.cs`

**Interfaces:**
- `UsageRow.GroupExtra(ServiceUsage)`: グループが2つ以上のとき、2つ目以降1つにつき 44。行の高さ・取得時刻・警告の位置に足す。
- `PopupForm.SetUsage` は受け取った数に行を合わせる（`rows` は `UsageRow[]` のまま）。
- `TrayContext` の最後の引数 `Func<CancellationToken, bool, Task<ServiceUsage>> antigravitySource = null`。`source == null`（本番）のときだけ `new AntigravityUsage().FetchAsync`。

- [ ] UI テスト（行が4つになる・`null` で3つに戻る・例外でもほかの行が残る・共有データは3サービス）を足し、実装する。
- [ ] `build.ps1 -NoPublish` で全部通す。

### Task 3: 文書と実機

- [ ] `README.md`・`docs/data-sources.md`・`docs/privacy.md`・`docs/alerts.md`・`docs/portable-readme.md`・`docs/verification.md` を直す。
- [ ] `Diagnostics.exe --live` の画像で、実際の値と見た目を確かめる。
