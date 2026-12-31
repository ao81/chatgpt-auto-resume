# ChatGPT Auto Resume

[![Build](https://github.com/ao81/chatgpt-auto-resume/actions/workflows/build.yml/badge.svg)](https://github.com/ao81/chatgpt-auto-resume/actions/workflows/build.yml)

ChatGPTのWindowsアプリが使用量の上限で止まったとき、回復を待って、同じチャットへ続きの依頼を自動で送るアプリです。
使用量の上限を回避するものではありません。回復するまで待ち、通常の操作と同じように1回だけ送ります。

## 動作環境

- Windows 10（1903以降）または Windows 11
- ChatGPTのWindowsアプリ（ブラウザ版には対応していません）

管理者権限、インストール、追加のランタイムは不要です。

## 使い方

1. [Releases](https://github.com/ao81/chatgpt-auto-resume/releases/latest) から `ChatGPTAutoResume.exe` をダウンロードします。
2. ChatGPTアプリで、続けたいチャットを開きます。入力欄は空にしておきます。
3. `ChatGPTAutoResume.exe` を起動し、「画面を確認」を押します。何も送りません。
4. 記録に「入力欄 ○」と出て、「会話の文章」が1個以上なら「開始」を押します。

「これは案内文ですか？」と聞かれることがあります。何も入力していないときに薄く表示される文章なら「はい」、自分で書いた文章なら「いいえ」を選んでください。

署名のない個人製作のアプリなので、ダウンロード時や初回の起動時に、ブラウザやWindowsの警告が出ることがあります。
ダウンロードしたファイルが公開したものと同じかは、`SHA256SUMS.txt` の値と次の結果を比べると確認できます。

```powershell
Get-FileHash ChatGPTAutoResume.exe -Algorithm SHA256
```

### 時刻を自分で指定する

「再開する時刻を自分で指定する」にチェックを入れて時刻を選び、「開始」を押します。上限の表示を検出できない場合に使います。
開始時に開いていたチャットへ、指定した時刻に1回送ります。

### 監視中の注意

- 上限を検出するまでは、ChatGPTを最小化しないでください。検出した後は最小化しても構いません。
- PCをロックしないでください。ロック中は送れず、解除した後に送ります。
- 監視中は自動スリープと画面消灯を止めます。ふたを閉じる操作や手動のスリープは止められません。
- 送信するときは、ChatGPTのウィンドウが前面に出ます。

## 動作の仕組み

10秒ごとに、WindowsのUI Automationで画面上の文章を読みます。

| 状況 | 動作 |
|---|---|
| 上限の表示に回復時刻がある | その時刻の2分後に送る |
| 回復時刻がない | 検出の5時間2分後に送る |
| 回復日だけが書かれている | その日が終わった後に送る |
| 起動時点で回復時刻を過ぎている | 古い表示とみなし、送らない |

次の場合は送らずに待ち、解消すると送ります。

- 待つ前と別のチャットが開いている
- 入力欄に文章がある
- キーボードかマウスを操作している（3秒間操作がなければ送る）
- ChatGPTが起動していない、またはPCがロックされている

待っている間に自分で会話を進めた場合は送りません。送信に成功したか確認できない場合は、二重送信を防ぐために停止します。
1回の起動で自動送信するのは最大3回です。

回答が途中で切れたかどうかは、画面だけでは確実に判定できません。そのため標準の文章では、最後まで書き終えていれば「完了済み」とだけ答えるよう頼んでいます。この場合も使用量を少し消費します。

## 扱う情報

- 読み取った会話はメモリ上で照合に使うだけで、ファイルへの保存や外部への送信はしません。
- `%LOCALAPPDATA%\ChatGPTAutoResume` に保存するのは、送る文章と、登録した案内文だけです。
- 貼り付けにクリップボードを使います。元の内容が文字なら送信後に戻しますが、画像やファイルは戻りません。

## 確認できていること

| 項目 | 状態 |
|---|---|
| 回復時刻の読み取り、待機、二重送信の防止 | 自動テストで確認 |
| Windows上での読み取り、貼り付け、送信 | 模擬のChatGPTアプリを使った自動テストで確認 |
| 本物のChatGPTアプリの入力欄と文章の構造 | 2026年12月に確認（日本語表示、Workモード） |
| 本物のChatGPTアプリに出る上限の文章 | 日本語表示の1種類を確認し、自動テストに追加 |
| 本物のChatGPTアプリで上限に達してから再開するまで | **未確認** |

上限の表示を検出できなかった場合は、表示された文章を [Issues](https://github.com/ao81/chatgpt-auto-resume/issues) で知らせてください。
ChatGPTアプリの更新で画面の構造が変わると、動かなくなることがあります。

## 利用規約について

[OpenAIの利用規約](https://openai.com/policies/terms-of-use/)は、出力を自動で抜き出すことや、利用制限を回避することを禁じています。
このアプリは回復を待ち、読み取った文章も保存しませんが、画面を自動で読んで操作します。規約に反しないことを保証するものではないため、内容を確認したうえで使ってください。

OpenAIが提供、承認しているアプリではありません。

## 開発

必要なもの: Windows、.NET SDK 8以降、Node.js 22以降（通しテストのみ）

```powershell
# ビルド
dotnet build src/ChatGPTAutoResume -c Release

# 単体テスト（通しテストは自動で省略される）
dotnet test tests/ChatGPTAutoResume.Tests

# 通しテスト。実行中はキーボードとマウスに触れない
cd tests/fake-chatgpt
npm ci --ignore-scripts
node node_modules/electron/install.js
npm run dist
$env:FAKE_CHATGPT_EXE = "$PWD\dist\ChatGPT.exe"
cd ../..
dotnet test tests/ChatGPTAutoResume.Tests
```

通しテストを動かす前に、本物のChatGPTアプリを終了してください。起動したままだと、そちらが操作の対象になることがあります。

| 場所 | 内容 |
|---|---|
| `src/ChatGPTAutoResume/LimitText.cs` | 上限の表示の判定、回復時刻の読み取り |
| `src/ChatGPTAutoResume/ResumeMonitor.cs` | 検出、待機、再開の進行 |
| `src/ChatGPTAutoResume/ChatWindow.cs` | 画面の読み取り、貼り付け、送信 |
| `src/ChatGPTAutoResume/MainForm.cs` | 操作画面 |
| `tests/ChatGPTAutoResume.Tests` | 単体テストと通しテスト |
| `tests/fake-chatgpt` | Electron製の模擬ChatGPTアプリ |

`v` で始まるタグをプッシュすると、GitHub Actionsがテストし、すべて通った場合だけリリースを公開します。リリースノートは `docs/releases/<タグ名>.md` に書きます。
