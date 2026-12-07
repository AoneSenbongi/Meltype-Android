# 本家Meltypeへの追随手順

## 現在の基準

- 本フォークの基準は本家v1.3.0（6310c44b728d5ad88284853f9ef37ea224993b18）。統合の記録は [UPSTREAM_1_3_0.md](UPSTREAM_1_3_0.md)。
- 本家最新安定版はv1.8.0（2026-12-07公開）。
- Android 1.4.1は本家1.3.0基準のまま公開した。v1.8.0の辞書データは取り込み済みで、Coreの同期は未実施（下記）。

## v1.8.0との差分（2026-12-07に `android/tools/sync_upstream_check.py v1.8.0 --apply-dictionaries` で確認・適用）

- `dictionaries/`：既存16ファイルを変更し、新規18ファイルを取り込んだ（chemical-elements、counters、countries、domain-greek-letters、english-prefixes、exchange-rates、greetings、kana-layouts、kanji-parts、katakana、katakana-spellings、keigo、names、radicals、readings-extra、readings-rare、romaji-azikほか）。Coreコードは本家1.3.0系のままのため、本家で追加された辞書ファイルの一部は未使用です。
- `src/Meltype.Core/`：v1.7.1時点の差分に加え、さらに大規模な再編がある（227ファイル対象。変更40件・本家のみ179件）。コードの同期は未実施で、手順3の3方向比較で後日行う。

## v1.7.1との差分（2026-12-06に `android/tools/sync_upstream_check.py v1.7.1` で確認）

- `dictionaries/`：既存16ファイルが変更され、新規9ファイル（countries、exchange-rates、greetings、kanji-parts、katakana、names、radicals、readings-extra、readings-rare）が追加されている。
- `src/Meltype.Core/`：CompositionControllerの分割（.Commit/.Context/.Conversion/.Keys/.View）、Utility変換（Calculator、Clock、Currency、ExchangeRates、KanjiNumber、Now等）、Dictionary/・Libraries/・Engine/・Ime/・Learning/ へのファイル再編など、大規模な変更がある。単純な上書きでは統合できず、3方向比較が必要。

## 同期手順（v1.8.0安定版が出た後）

1. 差分確認：

   ```
   python android/tools/sync_upstream_check.py v1.8.0
   ```

2. 辞書データだけ先に更新する：

   ```
   python android/tools/sync_upstream_check.py v1.8.0 --apply-dictionaries
   ```

3. `src/Meltype.Core/` は3方向比較（基準v1.3.0 → 本家新版 → Android現行）で統合する。
   - 本家のファイル移動・分割に追随し、csprojのコンパイル対象と埋め込みリソースを確認する。
   - 次のAndroid固有部分は保持する：
     - `android/` 配下すべて（入力サービス、GODAN/カナ12、端末内AI連携、更新通知）
     - `Composition/ClauseBoundaryHistory.cs`、`CompositionController.RomanReview.cs`、`ContextEvaluation.cs`、`MeltypeSession.cs`
     - `Config/InputPreferences.cs`（Android設定）
     - `dictionaries/domain-*.txt`（分野辞書。本家には無い）
   - 競合しやすいのは CompositionController / CompositionText / Detection 配下 / Config/Settings。

4. 検証：本家側の共通試験に相当するものとAndroid回帰テスト（`Meltype.Android.Tests`）を通し、実機で通常変換・誤字補正・学習禁止欄・カナ12の数字・記号入力を確認する。
5. 本資料と `UPSTREAM_<版>.md` を更新し、Androidの版番号を上げる。

## 注意

- 同期作業では個人データ（ユーザー辞書・学習データ）を配布物やGitに含めない。
- 本家側のWindows/macOS/Linux専用UIはAndroidへ移さない（従来方針）。
