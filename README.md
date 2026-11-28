# Disk Space Analyzer

Windows 11 x64 向けのオフライン容量分析アプリです。ドライブまたは任意のフォルダーを選ぶと、フォルダーツリー・詳細一覧・ツリーマップを連動して確認できます。大容量ファイルのランキング、拡張子別集計、名前・拡張子・容量の検索に対応します。

## 起動

配布物は `artifacts/release/v0.9.0-preview.2/win-x64/` に生成します。

| 形式 | 起動方法 | 設定の保存先 |
| --- | --- | --- |
| インストーラー版 | `DiskSpaceAnalyzer_Setup.exe` を実行し、スタートメニューから起動 | `%LOCALAPPDATA%\DiskSpaceAnalyzer\Installed` |
| ポータブル版 | `DiskSpaceAnalyzer_Portable.zip` を展開し、フォルダー内の EXE を起動 | 実行フォルダー内の `UserData` |
| 単体EXE版 | `DiskSpaceAnalyzer.exe` を直接起動 | EXE と同じ場所の `UserData` |

3形式とも .NET ランタイムを同梱します。フォルダーのパスを起動引数に渡すと、その場所の分析から始められます。

単体EXE版とポータブル版の設定ファイルは、EXE の隣の `UserData/settings.json` です。別の場所へ持ち運ぶときは、アプリを終了して EXE の入ったフォルダーごと移動してください。保存先に書き込めない場合は、その起動中だけ設定を使います。

旧単体EXE版（preview.1）の設定を引き継ぐ場合は、アプリを終了し、`%LOCALAPPDATA%\DiskSpaceAnalyzer\SingleExe\settings.json` を新しい EXE の隣の `UserData` にコピーしてください。単体EXE版の起動時には、.NET が描画用 DLL を Windows の一時フォルダーに展開する場合があります。

## 分析と操作

- 容量は取得済みのファイルの論理サイズをパス単位で集計します。ドライブの使用率は OS が現在のユーザーに報告する容量から計算します。
- ジャンクションなどのリンクやクラウドの再解析ポイントを持つディレクトリは走査対象外です。クラウドファイルはディレクトリエントリのメタデータだけを参照します。
- アクセス拒否や中止は結果に表示します。部分結果は判明分を表示し、未取得の値は「—」で示します。
- ツリーマップのフォルダーをダブルクリックすると、その階層に移動します。一覧の右クリックから既定アプリで開く、エクスプローラー表示、パスコピー、プロパティを利用できます。
- Ctrl+O でフォルダー選択、Ctrl+F で検索、F5 で再分析、Esc で中止確認を開きます。検索の容量条件は MiB です。
- この開発版は読み取り専用の標準分析を提供します。割り当てサイズ、履歴比較、CSV出力、ごみ箱への移動は正式版に向けた開発項目です。

## 開発

C#、.NET 10 SDK、WPF を使用します。Windows の PowerShell 7 で実行してください。

```powershell
dotnet build DiskSpaceAnalyzer.slnx
dotnet run --project src/DiskSpaceAnalyzer.App
dotnet run --project tests/DiskSpaceAnalyzer.Checks -c Release
pwsh -File scripts/publish.ps1
```

この作業フォルダーでは `.tools/dotnet/dotnet.exe` から SDK を利用できます。配布物の生成には NSIS 3 が必要です。`-MakeNsis` と `-DotNet` で実行ファイルを指定できます。

テストの `--ui` オプションは専用の非表示デスクトップで画面を検証します。`--benchmark 100000` は検証用フォルダー内に10万件のファイルを作成し、標準スキャンの集計終了までを5回計測してから片付けます。`--packages <配布先>` は7-Zipでセットアップの中身を取り出し、3形式の実行ファイルを専用デスクトップで起動して同じデータを分析します。
