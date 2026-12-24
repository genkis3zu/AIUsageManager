# AI Usage Manager 機能の整理

2026-12-24 時点の `main`（3feefe8）のコードを読んでまとめたものです。導入の手順は [README](../README.md) と `docs/` の各説明書にあります。

- トレイアプリの版: 1.1.0（開発版。公開している Release は v1.0.0）
- Stream Deck プラグインの版: 1.8.0

## 全体の構成

| 部品 | 役割 | 使用量の受け取り方 | 主なファイル |
|---|---|---|---|
| トレイアプリ | 取得・表示・通知・日誌への記録 | 各サービスから取得する | `src/` |
| Stream Deck プラグイン | キーに表示し、押すと操作する | トレイアプリから5秒ごとに受け取る | `streamdeck/` |
| Obsidian プラグイン | ノート上部に表示、Claudian への受け渡し | トレイアプリから15秒ごとに受け取る | `obsidian/` |
| Windows ウィジェット | ウィジェットボード（Win+W）に表示 | 自分で5分ごとに取得する | `widgets/` |

- トレイアプリから Stream Deck と Obsidian へは、この PC の同じ利用者だけが読める名前付きパイプで渡します（`src/Snapshot.cs`）。
- Claude と Codex の取得結果は `%USERPROFILE%\.ai-usage-shared\` に置き、ほかのアプリと共有します。自動の更新では270秒、手動の更新では180秒以内の結果があれば、取得先を呼ばずに使います（`src/SharedUsage.cs`）。

## 最初から動く機能

### 使用量の取得

| サービス | 取得する枠 | オンラインで取れないとき | 表示する場所 |
|---|---|---|---|
| Claude | 5時間、週、モデル別の週（最大4枠） | `~/.claude/usage-cache.json` | すべて |
| Codex | 5時間、週 | `~/.codex/sessions` の記録 | すべて |
| Grok | 週 | CLI の記録（契約名） | すべて |
| Antigravity | Gemini と Claude・GPT の、それぞれ5時間と週 | — | トレイと Stream Deck だけ |

- トレイアプリは5分ごとに更新します。Antigravity は `agy` コマンドを使い、約10分ごとです。
- ログインが必要なときは、トレイの一覧・メニュー、Stream Deck、ウィジェットから公式 CLI のログインを始められます（Claude・Codex・Grok）。
- 関係するファイル: `Providers.cs`、`Parsers.cs`、`GrokWebBilling.cs`、`Antigravity.cs`、`Login.cs`

### 表示・通知・予測

| 機能 | 内容 | 設定 | 関係するファイル |
|---|---|---|---|
| 一覧の窓 | 使用量、警告、AIの状況、対応待ち（最大4行）。F5 で更新、Esc で閉じる | テーマ: Windows に合わせる・ライト・ダーク | `PopupForm.cs` |
| 使用量の通知 | 90%・95%・100%、急増（5〜15分で10ポイント以上）、到達予測 | すべて・90/95/100%のみ・なし（初期はすべて） | `Alerts.cs` |
| 到達予測 | 過去の使い方から、リセットまでに上限へ届くかを推定。最大90日分を暗号化して保存 | メニューから学習の状態を確認・削除 | `Forecast.cs`、`ForecastHistory.cs`、`Pace.cs` |
| AIの状況 | Anthropic と OpenAI の障害、週の枠のリセット（1時間表示） | なし | `Status.cs` |
| 対応待ち | Claude Code と Codex の、質問・確認を待っている作業。完了は30分表示 | 通知は3分後から10分ごと・1分後から5分ごと・なし | `Waiting.cs` |
| サインイン時の起動 | Windows のサインイン時に常駐を始める | 初期はオフ | `Startup.cs` |

テーマ、2種類の通知、サインイン時の起動、入力窓を開くキーは、トレイの右クリックメニューの「設定…」で変えます（`SettingsForm.cs`）。

対象外のもの:

- 予測: Antigravity は学習しません。ウィジェットは予測を表示しません。
- AIの状況: xAI（Grok）は見ません。
- 対応待ち: Codex の承認待ちは出ません。通知は待ち始めから60分までです。

## 設定すると動く機能（日誌まわり）

トレイアプリと同じフォルダーの `settings.ini` に書いた機能だけが動きます。書き方は [streamdeck-guide.md](../docs/streamdeck-guide.md) にあります。

下の表の機能には、日誌の場所を書く `now_doing_note` も要ります。無くても動くのは、入力窓を開くキーと、入力窓のボタンのうち「文を入れる」「命令の結果をコピーする」だけです。

| 機能 | 内容 | 必要な設定 | 関係するファイル |
|---|---|---|---|
| いまやってること | 小さな入力窓から、日誌の「日中ログ」に時刻と1件を書く | `now_doing_note` | `NowDoing.cs`、`NowDoingForm.cs` |
| 入力窓を開くキー | 組み合わせのキー、または Ctrl・Shift・Alt の2回押し | `now_doing_hotkey`（設定の窓でも可） | `Hotkey.cs`、`DoubleTap.cs` |
| 入力窓のボタン | 文を入れる・記録する・命令の結果をコピーする（Alt+1〜9） | `now_doing_button1`〜`9` | `NowDoingCommand.cs` |
| Claudian への送信 | Enter で日誌に書いて Obsidian の Claudian にも送る。Ctrl+Enter は記録だけ | `now_doing_claudian=on` と Obsidian プラグイン | `obsidian/src/claudian.js` |
| 記録後の命令 | 日誌に書いたあと、自分のスクリプトを動かす | `now_doing_after` | `NowDoingScript.cs` |
| まだのこと | 自分のスクリプトが出す一覧を表示し、「着手」「済み」を付ける | `now_doing_reminder`（「済み」を付けるには `now_doing_done` も） | `Reminder.cs`、`ReminderForm.cs` |
| AI の完了の記録 | 終わった作業を日誌に2行で残す | `now_doing_ai_done=on` | `AiDone.cs` |
| AI の完了の詳しい記録 | 頼んだこと・返事・コミットも残す。会話の記録を読む | 上に加えて `now_doing_ai_done_detail=on` | `AiDoneDetail.cs`、`AiTurns.cs` |

補助の設定:

| 設定 | 内容 |
|---|---|
| `now_doing_heading` | 書き込む見出し（初期は `## 📝 日中ログ`） |
| `now_doing_before` | 節の終わりとみなす行の書き出し |
| `now_doing_list` | 入力窓に出す「まだのこと」の命令 |
| `now_doing_workdir` | 命令を動かすフォルダー（初期はアプリのフォルダー） |
| `now_doing_ai_done_exclude` | 記録しない作業フォルダー（`;` で区切る） |

上限は、記録が200文字、Claudian への送信が4000文字です。`.bat` と `.cmd` は命令に使えません。

## Stream Deck のキー（8種類）

| キー | 表示 | 押したとき |
|---|---|---|
| Claude・Codex・Grok・Antigravity | 使用量とリセットまでの時間 | 短く: 表示の形を変える（要ログインの表示中はログイン）。長く: 色を変える |
| AIの状況 | 会社ごとの状態 | 公式の状態ページを開く |
| 対応待ち | 件数と、いちばん長く待っている作業 | その作業のアプリを開く |
| いまやってること | 最後の記録と、そこからの時間 | 入力窓を開く |
| リマインダー | まだのことを1件ずつ。時刻が来ると色と枠で知らせる | 短く: 次の1件。長く: 日誌と「まだのこと」の窓を開く |

- 使用量のキーは、形が3種類、色が6種類です。使用済みと残りのどちらを出すかも選べます。
- 「未接続」のときに、使用量・AIの状況・対応待ちのキーを押すと、トレイアプリを起動します。
- Stream Deck の起動から1分以内にトレイアプリが動いていなければ、1回だけ自動で起動します。
- リマインダーのキーは、キーの設定画面に入れた命令を1分ごとに動かします。`settings.ini` の命令とは別の設定です。

## Obsidian と Windows ウィジェット

| 部品 | できること | 必要なもの・制限 |
|---|---|---|
| Obsidian | ノート上部の表示（標準3行・縮小1行）、更新、アプリを開く、Claudian への受け渡し | アプリの場所の設定。本文には書き込まない |
| ウィジェット | 中・大の2サイズ、更新、ログイン、アプリを開く | Windows 11（x64）、開発者モード。Claude・Codex・Grok だけ |

## 保存するファイル

| 場所 | 内容 |
|---|---|
| アプリのフォルダーの `settings.ini` | トレイアプリの設定（サインイン時の起動だけは Windows の登録に保存） |
| `%LOCALAPPDATA%\AIUsageManager\forecast-history-2.dat` | 予測の学習（暗号化） |
| 同じフォルダーの `app-location.json` | アプリの場所。Stream Deck が起動に使う |
| 同じフォルダーの `now-doing-last.md`、`ai-done-last.md` | 日誌に書く直前の控え |
| 同じフォルダーの `claudian-message.json` | Claudian へ渡す文。受け取ると消える |
| `%USERPROFILE%\.ai-usage-shared\` | ほかのアプリと共有する、Claude と Codex の取得結果 |

外部との通信と、読むファイルの詳しい説明は [privacy.md](../docs/privacy.md) にあります。

## 起動時の引数

| 引数 | 動き |
|---|---|
| なし | 常駐を始める。すでに動いていれば一覧を開く |
| `--show` | 一覧を開く。動いていなければ常駐も始める |
| `--background` | 窓を出さずに常駐を始める |
| `--refresh` | 使用量を更新する。動いていなければ常駐を始める |
| `--login-claude`、`--login-codex`、`--login-grok` | 公式 CLI のログインを始める。動いていなければ常駐も始める |
| `--now-doing`、`--now-doing-tap` | いまやってることの入力窓を開く |
| `--reminder`、`--reminder-note` | まだのことの窓を開く（後者は日誌も開く） |
| `--obsidian-data`、`--widget-data`、`--widget-refresh`、`--widget-sample` | ほかの部品がデータを受け取るための内部用 |
