# Batch Package Importer

複数の `.unitypackage` を、並べた順にまとめてインポートする Unity エディタ拡張です。
アバター改変を始めるときのように、アバター・衣装・ギミックなどをたくさん読み込む場面で、1 つずつ Import ボタンを押す手間を省きます。

## 入れ方

**ALCOM / VCC**

Packages → Add Repository に、次のどちらかを追加して、Batch Package Importer を入れます。

```
https://monakalabo.github.io/vpm/index.json
```

(MonakaLabo のパッケージ全部のリスト)

```
https://monakalabo.github.io/vpm/pkg/com.monakalabo.batch-importer.json
```

(このツールだけのリスト)

**unitypackage**

[Releases](https://github.com/MonakaLabo/UnityPackageBatchImporter/releases) の `BatchImporter_<version>.unitypackage` を読み込むと、`Assets/MonakaLabo/BatchImporter/` に入ります。

## 使い方

1. メニューの `Tools/MonakaLabo/Batch Importer` でウィンドウを開きます。
2. unitypackage やフォルダをウィンドウにドロップします(「ファイルを追加…」「フォルダから追加…」でも並べられます)。フォルダは、中の unitypackage を名前順に全部並べます。
3. ドラッグで順番を入れ替えます。アバター本体など、土台になるものを先にします。入れたくないものはチェックを外します。
4. 「まとめてインポート」を押すと、上から順にインポートします。終わると結果を表示します。

## 注意

- インポートの確認の画面は出ません。パッケージの中身は全部インポートし、同じ場所にあるファイルは上書きします。
- インポートする前に、プロジェクトのバックアップを取っておくと安心です。
- スクリプトの入ったパッケージは、コンパイルが終わってから次のパッケージをインポートします。
- 壊れたファイルや見つからないファイルは、インポートせずに失敗として表示します。

## 動作環境

Unity 2022.3

## ライセンス

MIT
