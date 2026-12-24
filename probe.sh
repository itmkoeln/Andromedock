echo 'KERNEL=="kvm", GROUP="kvm", MODE="0666", OPTIONS+="static_node=kvm"' | sudo tee /etc/udev/rules.d/99-kvm.rules; sudo udevadm control --reload-rules; sudo udevadm trigger --name-match=kvm
S=$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager; yes | $S --licenses >/dev/null
A=$ANDROID_HOME/platform-tools/adb; E=$ANDROID_HOME/emulator/emulator
for api in 34 30; do
$S --install "emulator" "platform-tools" "system-images;android-$api;google_apis;x86_64" >/dev/null
echo no | $ANDROID_HOME/cmdline-tools/latest/bin/avdmanager create avd -f -n t$api -k "system-images;android-$api;google_apis;x86_64" >/dev/null
$E -avd t$api -port 5570 -no-window -no-audio -no-boot-anim -gpu swiftshader_indirect -accel on -memory 4096 >/tmp/emu.log 2>&1 & P=$!
timeout 400 $A wait-for-device; for i in $(seq 200); do [ "$($A shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = 1 ] && break; sleep 2; done; sleep 20
echo "PROBE == Android $api, $($A devices | tail -n +2 | tr '\n' ' ')"
printf '\x89PNG\r\n\x1a\n' > "/tmp/Büld mit 'Zeichen' & \$x (1).png"; head -c 3000000 /dev/urandom > /tmp/gross.bin
$A push "/tmp/Büld mit 'Zeichen' & \$x (1).png" "/sdcard/Download/Büld mit 'Zeichen' & \$x (1).png" | sed 's/^/PROBE push /'
$A push /tmp/gross.bin /sdcard/Download/gross.bin | tail -1 | sed 's/^/PROBE push /'
$A shell "content call --method scan_volume --uri content://media --arg external_primary" | sed 's/^/PROBE scan /'
sleep 3
$A shell "content query --uri content://media/external/file --projection _display_name --where \"_data like '%Download/%'\"" | sed 's/^/PROBE medien /'
$A shell "find /sdcard/Download /sdcard/Pictures /sdcard/DCIM /sdcard/Movies -type f -exec stat -c '%s %Y %n' {} + 2>/dev/null; echo ok" | sed 's/^/PROBE liste /'
mkdir -p /tmp/z$api; $A pull "/sdcard/Download/Büld mit 'Zeichen' & \$x (1).png" /tmp/z$api/bild.png | sed 's/^/PROBE pull /'; cmp "/tmp/Büld mit 'Zeichen' & \$x (1).png" /tmp/z$api/bild.png && echo "PROBE gleich"
$A emu kill; for i in $(seq 60); do kill -0 $P 2>/dev/null || break; sleep 1; done; done
