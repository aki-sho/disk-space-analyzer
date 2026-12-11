# NX Disk Space Analyzer

Windows 11 x64 向けの容量分析アプリです。ドライブまたは任意のフォルダーを選ぶと、フォルダーツリー・詳細一覧・ツリーマップを連動して確認できます。大容量ファイルのランキング、拡張子別集計、名前・拡張子・容量の検索に対応します。ディスクの分析にはインターネット接続が不要です。

## 起動

配布物は `artifacts/release/v0.9.0-preview.6/win-x64/` に生成します。

| 形式 | 起動方法 | 設定の保存先 |
| --- | --- | --- |
| インストーラー版 | `NXDiskSpaceAnalyzer_Setup.exe` を実行し、スタートメニューから起動 | `%LOCALAPPDATA%\DiskSpaceAnalyzer\Installed` |
| ポータブル版 | `NXDiskSpaceAnalyzer_Portable.zip` を展開し、`NXDiskSpaceAnalyzer.exe` を起動 | 実行フォルダー内の `UserData` |
| 単体EXE版 | `NXDiskSpaceAnalyzer.exe` を直接起動 | EXE と同じ場所の `UserData` |
| Microsoft Store 版 | Store のライブラリからインストール・更新 | アプリの設定画面に表示 |

全形式に .NET 10.0.16 ランタイムを同梱します。デスクトップ配布版ではフォルダーのパスを起動引数に渡すと、その場所の分析から始められます。

名称変更後も、従来の設定は各デスクトップ配布形式の保存先から引き継げます。

単体EXE版とポータブル版の設定ファイルは、EXE の隣の `UserData/settings.json` です。別の場所へ持ち運ぶときは、アプリを終了して EXE の入ったフォルダーごと移動してください。保存先に書き込めない場合は、その起動中だけ設定を使います。

旧単体EXE版（preview.1）の設定を引き継ぐ場合は、アプリを終了し、`%LOCALAPPDATA%\DiskSpaceAnalyzer\SingleExe\settings.json` を新しい EXE の隣の `UserData` にコピーしてください。単体EXE版の起動時には、.NET が描画用 DLL を Windows の一時フォルダーに展開する場合があります。

## 分析と操作

- 容量は取得済みのファイルの論理サイズをパス単位で集計します。ドライブの使用率は OS が現在のユーザーに報告する容量から計算します。
- ジャンクションなどのリンクやクラウドの再解析ポイントを持つディレクトリは走査対象外です。クラウドファイルはディレクトリエントリのメタデータだけを参照します。
- アクセス拒否や中止は結果に表示します。部分結果は判明分を表示し、未取得の値は「—」で示します。
- ツリーマップのフォルダーをダブルクリックすると、その階層に移動します。一覧の右クリックから既定アプリで開く、エクスプローラー表示、パスコピー、プロパティを利用できます。
- Ctrl+O でフォルダー選択、Ctrl+F で検索、F5 で再分析、Esc で中止確認を開きます。検索の容量条件は MiB です。
- ツリーマップは Tab でフォーカスし、矢印キーで選択、Enter で選択したフォルダーを開けます。小さいウィンドウでは画面全体をスクロールできます。
- この開発版は読み取り専用の標準分析を提供します。割り当てサイズ、履歴比較、CSV出力、ごみ箱への移動は正式版に向けた開発項目です。

## ヘルプ

- 「操作マニュアル」はアプリ内で読めます。F1 でも開けます。
- 「不具合報告」と「ご意見・ご要望」は、分類を選び、詳細を入力してから送信できます。ソフトウェア名、バージョン、OS と配布形式は自動で入力されます。送信には HTTPS の通知 API への接続が必要です。
- 「アップデートの確認」は現在のバージョンと GitHub の公開配布版を比較します。Microsoft Store 版の更新は Store のライブラリから確認できます。
- 「バージョン情報」から本体の利用条件と第三者ライセンスを読めます。報告フォームの「データの取り扱い」からプライバシーポリシーを確認できます。[LICENSE](LICENSE) · [EULA](EULA.txt) · [第三者通知](THIRD_PARTY_NOTICES.md) · [プライバシーポリシー](PRIVACY.md)
- [GitHub Issues](https://github.com/aki-sho/disk-space-analyzer/issues) の問い合わせは公開されます。個人情報、認証情報、機密のファイル名やパスを投稿しないでください。

## 開発

C#、.NET SDK 10.0.405、WPF を使用します。Windows の PowerShell 7 で実行してください。

```powershell
dotnet build DiskSpaceAnalyzer.slnx
dotnet run --project src/DiskSpaceAnalyzer.App
dotnet run --project tests/DiskSpaceAnalyzer.Checks -c Release
pwsh -File scripts/publish.ps1
```

ルートの `.tools/dotnet-10.0.405/dotnet.exe` に SDK を置くか、SDK を PATH に追加してください。配布物の生成には NSIS 3.13 と Windows SDK の MakeAppx が必要です。`-MakeNsis`、`-MakeAppx`、`-DotNet` で実行ファイルを指定できます。

ビルドにはソースのスナップショットを使用します。`BUILDINFO.json` は基準コミット、ソースの SHA-256、同梱ランタイム、Store パッケージのバージョンを記録します。`SHA256SUMS.txt` で配布物を照合できます。Store 用 MSIX は Partner Center への提出を想定した未署名のファイルで、この版のパッケージ番号は `1.0.6.0` です。

セットアップは新しいファイルの準備後に旧版を切り替えます。処理が中断された場合はアプリを閉じ、同じセットアップを再実行してください。旧版のファイルはインストール先に隣接する `.__nx-rollback` フォルダーに保持されます。以前の復旧用フォルダーは `.__nx-prior-*` として保持されます。復旧が不要になったものは内容を確認してから削除できます。

テストの `--ui` オプションは専用の非表示デスクトップで画面を検証します。`--benchmark 100000` は検証用フォルダー内に10万件のファイルを作成し、標準スキャンの集計終了までを5回計測してから片付けます。`--packages <配布先>` は7-Zipでセットアップの中身を取り出し、3形式の実行ファイルを専用デスクトップで起動して同じデータを分析します。

## 共通通知 API の利用仕様

[本番 API](https://v2.pretty-cute.info/feedback.php) に HTTPS で `POST` し、`Content-Type: application/json` を指定します。新しいソフトウェアを追加する際は、リクエストの `softwareName` に名前を設定します。`category` にはそのソフトウェアで定義した分類を指定できます。宛先はサーバー設定が決定します。

| フィールド | 入力条件 |
| --- | --- |
| `softwareName` | 80 UTF-16 コード単位までの1行。省略時は `Disk Space Analyzer` |
| `type` | `bug`（不具合報告）または `feedback`（ご意見・ご要望） |
| `category` | 80 UTF-16 コード単位までの1行。省略時は `未分類` |
| `version` | 80 UTF-16 コード単位までの1行 |
| `environment` | 256 UTF-16 コード単位までの1行 |
| `message` | 4,000 UTF-16 コード単位までの詳細。改行可 |

NX Disk Space Analyzer は `softwareName` に新名称を送信します。名称を省略する旧配布版には従来の既定値が適用されます。

```json
{
  "softwareName": "サンプルソフトウェア",
  "type": "feedback",
  "category": "操作性の改善",
  "version": "v1.0.0",
  "environment": "Windows 11 x64",
  "message": "結果の並び順を変更できるようにしてほしいです。"
}
```

指定するフィールドは文字列です。空白だけの値、1行の項目への制御文字・改行、`null` は入力エラーになります。リクエスト本文の上限は32 KiBです。

| HTTP | 結果 |
| --- | --- |
| `204` | メール送信成功 |
| `400` | JSON または入力内容が不正 |
| `405` / `415` | POST 以外のメソッド、または JSON 以外の Content-Type |
| `413` | リクエスト本文のサイズ超過 |
| `429` | 連続送信または重複送信の制限。`Retry-After` は再送までの秒数 |
| `503` | 通知サービスが送信を確認できなかった |

メールの件名は報告種別とソフトウェア名、本文は日本時間の送信日時、ソフトウェア名、分類、バージョン、利用環境、詳細です。

## ロリポップでの通知 API の配備

1. PHP 8.2 以降と `mbstring`・`openssl` が有効な環境で、`composer --working-dir=feedback/php install --no-dev --prefer-dist --no-plugins --no-scripts` を実行します。
2. `feedback/php/feedback.php` を `web/feedback-api/` に設置します。`web` と同じ階層に `disk-space-analyzer-feedback/` を作成し、権限を `0700` にします。Composer が生成した `vendor/` と、`sender`・`recipient`・`username`・`password` を持つ `smtp.json` をこの非公開ディレクトリに配置します。設定ファイルの権限は `0600` にします。`password` は空白を除いたアプリケーションパスワードです。
3. HTTPS の `feedback.php` から Gmail の SMTP に STARTTLS（587 番）で接続して送信できることを確認し、[feedback/endpoint.json](feedback/endpoint.json) の `url` に公開 URL を設定して `main` に反映します。配布済みのアプリは送信時に接続先を取得します。

送信の試行は接続元ごとに10分間で4件、全体で1時間に30件までです。同じ接続元から同じ内容を3分以内に送ると抑止します。制限の状態は非公開ディレクトリに保存されます。

## ASP.NET Core での通知 API の配備

1. `dotnet publish src/DiskSpaceAnalyzer.Feedback -c Release -o feedback-server` でサーバー用ファイルを生成します。.NET 10 の ASP.NET Core が動作するホストで `dotnet DiskSpaceAnalyzer.Feedback.dll` を起動し、`POST /api/feedback` を HTTPS で公開します。ホストから `smtp.gmail.com:587` に接続できるようにします。SMTP は STARTTLS を使用します。
2. ホスティング側のシークレット設定で `FeedbackMail__Sender`、`FeedbackMail__Recipient`、`FeedbackMail__UserName` に指定のアドレスを設定し、`FeedbackMail__AppPassword` にアプリケーションパスワードを設定します。リバース プロキシを使う場合は `X-Forwarded-Proto` と `X-Forwarded-For` をプロキシ側で設定し、ループバック以外の信頼するプロキシは `TrustedProxies__0` などに IP アドレスを指定します。送信制限の上限はサーバーのプロセス単位で適用されます。
3. `DISKSPACEANALYZER_FEEDBACK_URL` 環境変数に公開 URL を設定してアプリを起動し、両方のフォームからテストを送信します。受信後、[feedback/endpoint.json](feedback/endpoint.json) の `url` に公開 URL のみを設定して `main` に反映します。配布済みのアプリは送信時にこの設定を取得します。
