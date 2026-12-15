# KAGURA — 神楽

オリジナルの和風幻想を舞台にした、Windows向け3D無双アクションゲームの開発プロジェクトです。アニメ調のキャラクター、スタイリッシュな剣戟、広範囲攻撃と大規模戦闘を目指します。

## 開発環境
- Unity 6000.7.0f1 (6.7 LTS)、URP 17.7.0
- Blender 5.2.6 LTS（ローカル制作基準）
- Windows PC / 1920×1080。120 FPS目標、60 FPS維持目標（未計測）
- v0.1.0の戦闘プロトタイプを開発中です。Unity実機でのコンパイル・Play Modeは未検証です。

## 開発
- [v0.1.0 試遊手順・実機QA](Docs/V0_1_0_PROTOTYPE.md)
- `main`：安定版 / `develop`：開発統合用 / `feature/*`：個別作業
- [AI開発ルール](AGENTS.md) / [クラウド開発ガイド](Docs/CLOUD_DEVELOPMENT.md) / [公開前チェック](PUBLICATION.md)
- Unity Hubでプロジェクトルートを開き、指定バージョンで復元する。Library等の生成物はGitに含めない。
- PCの起動を必要としない基本検証は、Gitクローン後に実行できる。

```sh
python3 Tools/check_cloud.py
python3 -m unittest discover -s Tools/tests -v
```

この検証はUnityのコンパイル・ビルド・実機性能検証の代替ではありません。

## 権利
独自制作物の再利用許諾は現時点では未設定です。Unityテンプレート由来のファイルには [同梱の第三者ライセンス表示](ThirdPartyNotices/Unity-URP-Template.md) が適用されます。外部素材は個別の条件を確認してください。
