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
echo "PROBE roh: $($A shell 'cmd media_session volume --stream 3 --get' 2>&1 | head -3 | tr '\n' '|') / $($A shell settings get system volume_music_speaker)"
$A shell am stack list | head -12; $A shell "dumpsys window | grep mCurrentFocus; dumpsys activity activities | grep mLockTaskModeState"
ADV=$(sed -n "s/.*Advertising in: //p" emu.log)
timeout 500 dotnet run --no-build --project tests/Andromedock.Tests -- --probe "$ADV"
