echo 'KERNEL=="kvm", GROUP="kvm", MODE="0666", OPTIONS+="static_node=kvm"' | sudo tee /etc/udev/rules.d/99-kvm.rules; sudo udevadm control --reload-rules; sudo udevadm trigger --name-match=kvm
S=$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager; yes | $S --licenses >/dev/null
$S --install "emulator" "platform-tools" "system-images;android-34;google_apis;x86_64" >/dev/null
export ANDROID_AVD_HOME=$HOME/erst/avd ANDROID_EMULATOR_WAIT_TIME_BEFORE_KILL=60; mkdir -p $ANDROID_AVD_HOME
echo no | $ANDROID_HOME/cmdline-tools/latest/bin/avdmanager create avd -n t -k "system-images;android-34;google_apis;x86_64"
A=$ANDROID_HOME/platform-tools/adb; E=$ANDROID_HOME/emulator/emulator
backing() { for f in "$1"/*.qcow2; do python3 - "$f" <<'P'
import sys,struct
d=open(sys.argv[1],'rb').read(4096); o,n=struct.unpack('>QI',d[8:20]); print('BACK',sys.argv[1],'->',d[o:o+n].decode() if o else None)
P
done; }
boot() { $E -avd t -no-window -no-audio -no-boot-anim -gpu swiftshader_indirect -accel on -memory 4096 $* > /tmp/emu.log 2>&1 & P=$!
 timeout 400 $A wait-for-device; for i in $(seq 200); do [ "$($A shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" = 1 ] && break; sleep 2; done; echo "GEBOOTET $(( SECONDS )) $($A shell getprop sys.boot_completed)"; sleep 15; }
stop() { $A emu kill; for i in $(seq 90); do kill -0 $P 2>/dev/null || break; sleep 1; done; }
boot; $A shell "echo Level9 > /sdcard/stand.txt; settings put global probe_test 42; sync"; stop
ls -la $ANDROID_AVD_HOME/t.avd; cat $ANDROID_AVD_HOME/t.ini; backing $ANDROID_AVD_HOME/t.avd; grep -rIl "$HOME/erst" $HOME/erst | head -20
mkdir -p "$HOME/zweites laufwerk"
rsync -a --exclude snapshots --exclude '*.lock' --exclude tmpAdbCmds $HOME/erst/avd "$HOME/zweites laufwerk/"; mv $HOME/erst $HOME/weg
export ANDROID_AVD_HOME="$HOME/zweites laufwerk/avd"; sed -i "s|^path=.*|path=$ANDROID_AVD_HOME/t.avd|" "$ANDROID_AVD_HOME/t.ini"
echo "=== ohne Anpassung"; boot; echo "NACH UMZUG: $($A shell cat /sdcard/stand.txt) $($A shell settings get global probe_test)"; grep -iE "error|fatal|backing|could not|cannot|panic" /tmp/emu.log | head -20; stop
backing "$ANDROID_AVD_HOME/t.avd" 2>/dev/null || for f in "$ANDROID_AVD_HOME"/t.avd/*.qcow2; do head -c 2048 "$f" | strings | head -3; done
