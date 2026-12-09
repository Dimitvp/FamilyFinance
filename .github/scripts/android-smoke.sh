#!/usr/bin/env bash
# Installs the APK on the emulator, starts the app as a person would and checks that it is still running and did not
# crash or stop answering. The screen and the app's lines from the system log are left in "smoke/" for a person.
set -u
apk="$1"
package=bg.svara.familyfinance
mkdir -p smoke

adb wait-for-device
adb shell input keyevent 82   # unlock
adb install -r "$apk" || { echo "::error::APK did not install"; exit 1; }
adb logcat -c
adb shell monkey -p "$package" -c android.intent.category.LAUNCHER 1 >/dev/null

# The first start creates the database: give it time, and look twice, so a crash a little later is caught too.
ok=1
for wait in 30 30; do
  sleep "$wait"
  if [ -z "$(adb shell pidof "$package" | tr -d '\r')" ]; then
    echo "::error::The app is not running ${wait}s later"
    ok=0
    break
  fi
done

adb exec-out screencap -p > smoke/screen.png
adb logcat -d > smoke/logcat.txt
grep -E "FATAL EXCEPTION|ANR in $package|Process: $package|monodroid.*(Unhandled|abort)|F mono" smoke/logcat.txt > smoke/problems.txt
if [ -s smoke/problems.txt ]; then
  echo "::error::Crash or no answer in the system log:"
  cat smoke/problems.txt
  ok=0
fi

focus=$(adb shell dumpsys window | grep -E "mCurrentFocus|mFocusedApp" | tr -d '\r')
echo "$focus"
echo "$focus" | grep -q "$package" || { echo "::error::The app is not on the screen"; ok=0; }

[ "$ok" = 1 ] && echo "The app started and is running." && exit 0
exit 1
