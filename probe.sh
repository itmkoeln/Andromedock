echo 'KERNEL=="kvm", GROUP="kvm", MODE="0666", OPTIONS+="static_node=kvm"' | sudo tee /etc/udev/rules.d/99-kvm.rules; sudo udevadm control --reload-rules; sudo udevadm trigger --name-match=kvm
S=$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager; yes | $S --licenses >/dev/null
A=$ANDROID_HOME/platform-tools/adb; E=$ANDROID_HOME/emulator/emulator

$S --install "emulator" "platform-tools" "system-images;android-34;google_apis;x86_64" >/dev/null; ls -la /dev/kvm; free -g | head -2
export ANDROID_AVD_HOME=$HOME/avd ANDROID_ADB_SERVER_PORT=5044; mkdir -p $ANDROID_AVD_HOME; $A start-server
start() { echo no | $ANDROID_HOME/cmdline-tools/latest/bin/avdmanager create avd -f -n $1 -k "system-images;android-34;google_apis;x86_64" >/dev/null
 $E -avd $1 -port $2 -grpc $(($2+3000)) -grpc-use-token -no-window -no-audio -no-boot-anim -gpu swiftshader_indirect -accel on -memory 3072 -cores 2 >/tmp/$1.log 2>&1 & }
warte() { for i in $(seq 70); do [ "$(timeout 10 $A -s emulator-$1 shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = 1 ] && { echo "PROBE $1 gestartet nach $SECONDS s"; return; }; sleep 3; done; echo "PROBE $1 NICHT gestartet"; tail -25 /tmp/$2.log | sed 's/^/PROBE log /'; }
start eins 5580; warte 5580 eins; start zwei 5572; warte 5572 zwei
$A devices | sed 's/^/PROBE geraete /'; for p in 5580 5572; do echo "PROBE $p heisst $($A -s emulator-$p emu avd name | head -1)"; done
ps aux | grep -o "qemu-system[^ ]* .*-avd [a-z]*" | cut -c1-120 | sed 's/^/PROBE proc /'; grep -h "Advertising" /tmp/eins.log /tmp/zwei.log | sed 's/^/PROBE /'
sleep 20; A="$A -s emulator-5572"
N="Büld mit 'Zeichen' & \$x (1).png"; printf '\x89PNG\r\n\x1a\n' > "/tmp/$N"
$A push "/tmp/$N" "/sdcard/Download/$N" 2>&1 | tail -1 | sed 's/^/PROBE push /'
$A shell "content call --method scan_volume --uri content://media --arg external_primary" | cut -c1-150 | sed 's/^/PROBE scan /'; sleep 3
$A shell "content query --uri content://media/external/file --projection _display_name --where \"_data like '%Download/%'\"" | sed 's/^/PROBE medien /'
$A shell "find /sdcard/Download /sdcard/Pictures /sdcard/DCIM /sdcard/Movies -type f -exec stat -c '%s %Y %n' {} + 2>/dev/null; echo ok" | sed 's/^/PROBE liste /'
$A pull "/sdcard/Download/$N" /tmp/zurueck.png 2>&1 | tail -1 | sed 's/^/PROBE pull /'; cmp "/tmp/$N" /tmp/zurueck.png && echo "PROBE gleich"
A=$ANDROID_HOME/platform-tools/adb; $A -s emulator-5580 emu kill; sleep 25; echo "PROBE nach Ende von eins: $($A -s emulator-5572 shell getprop sys.boot_completed)"; $A -s emulator-5572 emu kill; sleep 20
