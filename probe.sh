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

export D=$ANDROID_AVD_HOME/t.avd
schreibe() { $A shell "echo $1 > /sdcard/$1.txt; settings put global wert_$1 42"; $A root >/dev/null 2>&1; sleep 2; $A wait-for-device; }
boot; stop; boot
# A: sofort beenden wie bisher   B: nach 4 s   C: 4 s und sync
for fall in alt neu; do
  $A shell "echo x$fall > /sdcard/$fall.txt; settings put global wert_$fall 42; dd if=/dev/urandom of=/sdcard/gross_$fall bs=1M count=20 2>/dev/null; md5sum /sdcard/gross_$fall" | tee /tmp/md5_$fall
  $A shell input keyevent KEYCODE_HOME; sleep 1.5; $A shell am force-stop com.android.settings; [ $fall = neu ] && $A shell sync
  stop; rm -rf $HOME/kopie_$fall; mkdir $HOME/kopie_$fall; rsync -a --exclude snapshots --exclude '*.lock' $D $HOME/kopie_$fall/; cp $ANDROID_AVD_HOME/t.ini $HOME/kopie_$fall/; boot
done
stop
for fall in alt neu; do export ANDROID_AVD_HOME=$HOME/kopie_$fall; sed -i "s|^path=.*|path=$ANDROID_AVD_HOME/t.avd|" $ANDROID_AVD_HOME/t.ini; boot
 echo "ERGEBNIS $fall: datei=$($A shell cat /sdcard/$fall.txt) wert=$($A shell settings get global wert_$fall) gross=$($A shell md5sum /sdcard/gross_$fall | cut -c1-8) soll=$(cut -c1-8 /tmp/md5_$fall)"; stop; done
