sudo apt-get update -qq >/dev/null; sudo apt-get install -y -qq libpulse0 libxkbfile1 libnss3 libxcb-cursor0 libxkbcommon-x11-0 >/dev/null 2>&1
sudo chmod 666 /dev/kvm; S=$ANDROID_HOME; B=$S/cmdline-tools/latest/bin; I="system-images;android-$1;$2;x86_64"
$B/sdkmanager --list 2>/dev/null | grep -E "system-images;android-(28|29|30|31);google_apis_playstore" | cut -c1-110
yes | $B/sdkmanager "$I" emulator platform-tools >/dev/null 2>&1; ls "$S/system-images/android-$1/$2/x86_64" | tr '\n' ' '
export ANDROID_AVD_HOME=$HOME/avd; mkdir -p $ANDROID_AVD_HOME
A=$S/platform-tools/adb; $A start-server 2>/dev/null
dotnet build tests/Andromedock.Tests 2>&1 | grep -E " error |rror\(s"
dotnet run --no-build --project tests/Andromedock.Tests -- --check-google 2>&1 | head -8
dotnet run --no-build --project tests/Andromedock.Tests -- --probe create; sed -i "s#\\\\#/#g" $ANDROID_AVD_HOME/andromedock-30.avd/config.ini; sed -i "s/^disk.dataPartition.size=.*/disk.dataPartition.size=4G/" $ANDROID_AVD_HOME/andromedock-30.avd/config.ini; grep -E "sysdir|lcd|density" $ANDROID_AVD_HOME/andromedock-30.avd/config.ini
cd /tmp; for p in io.appium.settings android-apidemos; do npm pack $p >/dev/null 2>&1; done; for t in *.tgz; do mkdir -p x-$t; tar xzf $t -C x-$t; done; APKS=$(find /tmp/x-* -name '*.apk'); cd - >/dev/null
$S/emulator/emulator -avd andromedock-30 -no-window -no-audio -no-boot-anim -gpu swiftshader -memory 4096 -no-snapshot -port 5580 -grpc 8580 -grpc-use-token >emu.log 2>&1 &
sleep 25; pgrep -f qemu-system >/dev/null || { echo "PROBE Absturz"; head -60 emu.log | cut -c1-250; cat $ANDROID_AVD_HOME/andromedock-30.ini; ls -la $ANDROID_AVD_HOME/andromedock-30.avd; cat $ANDROID_AVD_HOME/andromedock-30.avd/config.ini; exit 1; }; t0=$SECONDS; for i in $(seq 100); do [ "$($A shell getprop sys.boot_completed 2>/dev/null)" = 1 ] && break; sleep 3; done; echo "PROBE boot $((SECONDS-t0))s"; sleep 40
for k in ro.product.cpu.abilist ro.product.cpu.abilist32 ro.dalvik.vm.native.bridge ro.build.version.release sys.user.0.ce_available; do echo "PROBE $k=$($A shell getprop $k)"; done
NDK=$(ls -d $S/ndk/* | tail -1); BT=$(ls -d $S/build-tools/* | tail -1); PL=$(ls -d $S/platforms/android-3* | tail -1); mkdir -p old/lib/armeabi-v7a; echo 'int f(){return 1;}' > f.c
$NDK/toolchains/llvm/prebuilt/linux-x86_64/bin/armv7a-linux-androideabi30-clang -shared f.c -o old/lib/armeabi-v7a/libf.so
echo '<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="de.test.alt" android:versionCode="3"><uses-sdk android:minSdkVersion="9" android:targetSdkVersion="19"/><application android:label="Uraltes Spiel" android:hasCode="false"><activity android:name="android.app.NativeActivity"><meta-data android:name="android.app.lib_name" android:value="f"/><intent-filter><action android:name="android.intent.action.MAIN"/><category android:name="android.intent.category.LAUNCHER"/></intent-filter></activity></application></manifest>' > M.xml
$BT/aapt2 link --manifest M.xml -I $PL/android.jar -o old.apk && (cd old && zip -q -r ../old.apk lib) && $BT/zipalign -f 4 old.apk old2.apk
keytool -genkeypair -keystore k.jks -storepass android -keypass android -alias a -dname CN=x -keyalg RSA -validity 99 >/dev/null 2>&1; $BT/apksigner sign --ks k.jks --ks-pass pass:android --min-sdk-version 9 old2.apk
dotnet run --no-build --project tests/Andromedock.Tests -- $PWD/old2.apk
echo "PROBE uralt: $($A install old2.apk 2>&1 | tail -1)"; $A shell dumpsys package de.test.alt | grep -E "primaryCpuAbi|targetSdk" | sed 's/^/PROBE /'
for a in $APKS; do echo "PROBE install $($A install -r $a 2>&1 | tail -1)"; done
$A shell am stack list | head -12; $A shell "dumpsys window | grep mCurrentFocus; dumpsys activity activities | grep mLockTaskModeState"
ADV=$(sed -n "s/.*Advertising in: //p" emu.log)
timeout 500 dotnet run --no-build --project tests/Andromedock.Tests -- --probe "$ADV"
