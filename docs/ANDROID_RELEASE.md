# Android正式版のビルド・配布

Android 1.4.0はQWERTY/GODAN/カナ12を1アプリで扱う。通常appIdはjp.aonesenbongi.meltype、versionCode44。モデル同梱APK、対応ソース、GPL/第三者通知、初期設定、検証結果、SHA256を配布する。

## ビルド

1. .NET10とAndroid workload、JDK21、Android SDKを準備。固定Mozc 60fe4012e5eaa26805dbbb8e5548cbe6db4aaf98から両ABIのlibmozc.soとOSS mozc.dataを作る。[構成資料](ANDROID_PROTOTYPE.md)と.github/workflows/android-prototype.ymlを参照。
2. azooKey/llama.cpp commit10131b23ee0dbd9d03dfc618cec9fe3402919277を取得。android/zenz-native/Build-Android.ps1 -Ndk <NDK> -LlamaSource <source> -BuildRoot <output>でarm64-v8a/x86_64をビルドし、libmeltype_zenz.soをandroid/Meltype.Android/Native/<ABI>/へ置く。NDK r27dで検証した。
3. zenz-v3.2-small Q5_K_Mを用意しSHA256 29c223d4c23327b80fd13ebb5ab2555057a46317997d5da391584ffbef0db673を照合。[AI資料](ANDROID_ZENZ.md)とandroid/zenz-native/licensesを参照。Firebase公開構成は同梱するが秘密鍵・通知送信資格情報は含めない。
4. dotnet build android/Meltype.Android -c Release -p:LocalZenzModel=<model.gguf> -p:AndroidSdkDirectory=<sdk> -p:JavaSdkDirectory=<jdk> -p:EmbedAssembliesIntoApk=true。回帰はdotnet run --project android/Meltype.Android.Tests -c Release、JNI検査はpython android/tools/check_apk_jni.py --registration dynamic <apk>。ソース検査と通知送信テストも行う。
5. [署名手順](ANDROID_RELEASE_SIGNING.md)で既存署名履歴を保持して署名。appId・版番号・debuggable無効・両ABI・JNI・モデルSHA・通知文・16KB整列を確認し、署名した最終APKを実機へ上書き導入する。鍵の再生成やアンインストールは自動で行わない。

android-prototypeワークフローはMozcのみの試作ビルドで、正式モデル同梱・専用署名・正式Release公開は行わない。

## 公開前後

未処理PRとhead SHAを確認し、対象変更を判断。公開先・版番号・本文・ソースcommit・添付物ハッシュ・検証/制限を確定して提示し承認後にmainと版タグを更新する。公開後にタグ・添付物とSHA・本文を照合する。

正式Release公開は既存の更新通知ワークフローを起動し、通知ONの利用者へFCM配信する。この通知も公開前確認に含める。SNS投稿には別の指示が必要。

通常版からの上書き更新で設定・辞書・学習データを保持する。別appIdのGODAN試作のデータは自動移行しない。Android8.xは旧署名、Android9以降は専用署名という既存ローテーションを保持する。Android8.x実機と全アプリでの動作は未検証。
