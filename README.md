# FocusLock for Windows (Windows 7 SP1 → Windows 11)

Native **.NET Framework 4.8 WPF** desktop port of FocusLock with full feature parity to Android v8.4.1, shared Firebase Cloud backend (`focuslock-45e6a`), Strict Mode Watchdog Windows Service, and **inbuilt Chromium & Firefox extensions** that auto-install on first startup.

## What's Inside
1. **`FocusLock.Desktop` (`.NET 4.8` WPF):**
   - **Focus Timer:** Countdown, Stopwatch, Pomodoro, offline synthesized ambient sounds, Focus Setup → **auto-shows Ultra Focus Settings** → **Start Focus Now**.
   - **Focus Schedules & Full-Screen Alarms:** Schedule Editor → **auto-shows Ultra Focus Settings** → **Save Schedule**; full-screen Topmost alarm wakes monitor, forces volume loud, plays all 13 procedural FocusLock alarm tracks, and on **Slide to Start** opens the **Point-of-No-Return Planned Session Mode Picker** (Timer locked `>= plannedInterval`, Stopwatch Strict Lock until planned interval elapses, Pomodoro default `25-5` with dynamically locked minimum reps, zero Back/Close escape).
   - **App Blocker & Screen Time:** Live Win32 `.exe` usage tracker, Always / Focus / Daily Limit blocking, Strict Mode Anti-Tamper (blocks Task Manager, Regedit, Date & Time, Uninstall dialogs).
   - **YouTube Study Mode, Website Blocker & Shorts/Reels Shield:** Powered by the inbuilt browser extensions + local `127.0.0.1:47219` policy bridge + OS `hosts` file + window-title fallback.
   - **Shared Firebase Auth, Pro Coupons & Owner/Sub-Admin Console (`focuslock-45e6a`):** TLS 1.2 forced for Windows 7 SP1, 7-tap Version No. Owner Console (untappable for non-owners), server-verified glowing Sub-Admin Console button to the left of the golden Shield button, and strictly 1-time Admin Invite codes.
2. **`FocusLock.Watchdog`:** Companion `LocalSystem` Windows Service that keeps FocusLock running during Strict Mode.
3. **Inbuilt Extensions (`extensions/chromium` & `extensions/firefox`):**
   - Auto-extracted and registered on first startup (and silently elevated during Inno Setup installation) for **Google Chrome, Microsoft Edge, Brave, Opera / Opera GX, Vivaldi, and Mozilla Firefox** (`ExtensionInstallForcelist`, `External Extensions`, and Firefox `distribution\policies.json`).

## How to Build via GitHub Actions
1. Push `FocusLock-Windows-v1.0.0.zip` (or its extracted contents) to a GitHub repository with `.github/workflows/build-windows.yml`.
2. GitHub Actions automatically builds `FocusLock.exe`, `FocusLock.Watchdog.exe`, packs `focuslock-chromium.crx` + `update-crx.xml` + `focuslock-firefox.xpi`, and outputs **`FocusLock-Setup-Win7-11.exe`** in GitHub Releases & Artifacts.
