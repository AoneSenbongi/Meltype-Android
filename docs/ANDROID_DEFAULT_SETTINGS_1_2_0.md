# 初期設定（Android 1.2.0〜1.3.0）

Android 1.3.0でも保存済み設定を上書きしません。追加の配列はQWERTY、テーマはシステム、片手表示は全幅が初期値です。GODANでは学習を無効にし、QWERTYの保存値は保持します。旧EnterCommitsAsShownは保存互換性だけを維持し、QWERTYは表示済みの文字を確定します。

2026年10月27日の利用者指示により、普段使いの実機code31から読んだ設定を新規導入時の初期値にする。片手モードは0（全幅）。保存済みの利用者設定は上書きしない。モデル名はzenz、変換システム名はZenzai。本実装はzenzモデルとMozcの組み合わせ。

```json
{
  "Comma": "，",
  "Period": "．",
  "LearningEnabled": true,
  "CalculatorCandidates": true,
  "ConsonantAbbreviations": false,
  "ClipboardCandidates": false,
  "Predictions": true,
  "EnglishNamePredictions": true,
  "ShowCandidatesWhileTyping": true,
  "FullWidthParentheses": true,
  "CursorIntoBrackets": true,
  "SquareBrackets": false,
  "FullWidthSlash": false,
  "LaughterAfterKana": true,
  "FullWidthSpaceByDefault": false,
  "ShiftSpaceHalfWidth": false,
  "EnterCommitsAsShown": false,
  "FunctionKeysAffectSelectedClause": false,
  "AlphanumericKeyStartsAsTyped": false,
  "EnglishFirstInput": false,
  "ContextualLearning": false,
  "ShowTypedKeys": false,
  "LocalZenz": true
}
```
