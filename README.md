# Trajectory Log Tools

One Windows application for Halcyon / Ethos and TrueBeam trajectory logs (`.bin`, versions 4.0
and 5.1; see [TrueBeam](#truebeam) for what is supported there). It
combines four earlier tools:

| Earlier tool | Now |
|---|---|
| TrajectoryLogConverter (GUI + `HalcyonTrajectoryLogTool`) | **Export** (v4.0 `.bin`, CSV, full CSV); CLI `to-v4`, `to-csv`, `to-v5`, `version`, `compare` |
| `TrajectoryLogDump.cs` | **Raw** tab of a log, and **Export > Raw dump**; CLI `dump` |
| `compare_trajectory_logs.py` | **Compare**; CLI `compare-delivery` |
| `LogToEclipseMlc.cs` | **Rebuild Eclipse MLC**; CLI `reconstruct-mlc` |

The analyses work straight from the `.bin` log; you no longer have to export a CSV first. CSV
exports, from this tool or the old converter, still work as input.

A second, small app, **Trajectory Log Converter**, does one job: converting v5.1 logs to v4.0
(see [below](#trajectory-log-converter)). It uses the same conversion code.

## The application

The window has two parts: **Open logs** on the left and the selected log (or what you're doing
with it) on the right.

**Open logs.** Logs are opened from anywhere and each keeps its own location, so two logs from
different folders or drives sit side by side. No folder is remembered as a default.
* **Ways to open:**
  * **Open** (Ctrl+O) picks one or more files;
  * the **▾** menu has **Add from folder…** and **Recent logs**. Add from folder can include
    subfolders and filter by when the log was treated:
    * a **period**: from a start date and time to an end date and time (e.g. 20/10/2026 11:00 to
      21/10/2026 14:30; the end minute is included);
    * **times of day**, on every day (within the period when both are ticked), e.g. 08:00 to
      12:00 for the morning sessions; 22:00 to 02:00 runs past midnight;
  * you can drag files or folders anywhere onto the window;
  * the Eclipse launcher, or a file dragged onto the exe, opens a log straight away.
* **Each entry** shows the plan name and **patient ID** (from the log's metadata), fields,
  treatment date, version and folder. The filter matches the patient ID too.
  The patient ID is also shown on the log page, on both sides of Compare (with a warning when
  A and B are different patients), on the Rebuild page and its deliveries, in Export and in the
  details windows. Badges mark **Interrupted** deliveries and logs whose **CRC failed** (still
  opened, with a warning).
* **Ticking** logs selects them for **Compare** (two) or **Export…** (any number). **✕** closes
  them; nothing is deleted.
* The pane folds to a narrow strip (‹) when you want the room.

**A log** has key facts across the top (MU delivered vs planned, duration, interruptions, MLC
error, file status) and four tabs:
* **Overview:** the delivery timeline (beam on, interruptions and planned holds, with details on
  hover), the per-field table (gantry and collimator in IEC, MU, beam-on time, MLC error), beam
  holds, and the header and metadata.
* **Axes:** pick an axis to see expected and actual, and actual − expected underneath (zooming
  one zooms both), against time or control point.
* **MLC:** actual − expected for every leaf, beam on, against time or control point, with the
  RMS per leaf beside it and the worst leaves named.
* **Raw:** the whole file as stored (header with byte offsets, subbeams, every value, CRC), with
  find.

From a log: **Compare with…** (another log, or the plan's DICOM RT Plan), **Rebuild Eclipse MLC…** and **Export…**.

**Compare** (two ticked logs, or *Compare with…*) works answer first:
* it says what was compared (same plan delivered twice, or plans that differ);
* cards show the MLC, gantry and MU differences, marked within or over your tolerances if you set
  them in Settings;
* below are the leaf-difference map and the gantry and MU charts, then folded details: planned
  differences, per field, beam holds, all statistics, the full report;
* the gantry and MU charts share one legend, above them, and zoom and pan separately;
* **File differences (validation) → Compare the files…** opens the **File comparison** window,
  which compares every stored value, for example to check a v4.0 conversion against its original.
  At the top: what is compared, the verdict and one row of counts (header, metadata, subbeams,
  axes, stored values), and what was ignored. Below, tabs that fill the window:
  * **Axes:** every axis (how many values differ, expected / actual, in how many snapshots, the
    largest difference, values that are "no value" in one log only, and where it starts) and,
    under it, the values that differ on the axis picked;
  * **Header and subbeams:** the fields that differ, A and B side by side, one row per metadata
    line (Patient ID, Plan Name, …);
  * **As text:** what the command line prints.

The **←** button goes back to the log. You can drop a log onto A or B to replace it. **Save report…** writes the report, tables and figure.

**Compare with plan.** B can also be the plan's **DICOM RT Plan** (`RP….dcm`, as exported from
Eclipse / ARIA): pick it with *Compare with…* on a log, with *Change…* on B, or drop it on B (or
on the window while a log is shown). A DICOM file is recognised by its content, with or without
the `.dcm` extension. The plan is read for that comparison only: it is not added to Open logs or
Recent logs. Each field of the log is paired with a treatment beam of the plan by name (else by
number of control points and the plan values that fit best); set-up (kV) beams are ignored, and
plan beams not in the log are listed (usual when each field has its own log). The page answers
three questions:
* **Is it this plan?** Patient ID and plan UID (the log records the plan's SOP Instance UID): a red
  warning when they differ.
* **Did the machine get the plan as approved?** The *plan check* compares the log's planned
  (expected) leaf positions, gantry, collimator and MU with the plan. The machine's planned
  trajectory is the plan's straight lines except that it rounds the corners where a leaf turns
  back, so the check uses the snapshots in the middle of each control-point interval; there they
  match the plan to within 0.001 mm, and a change of 0.1 mm to one control point of the plan is
  found. *Differs* means another plan or plan version, or a transfer problem.
* **How accurately was it delivered?** The plan gives values at its control points and moves every
  axis linearly in MU between them, so it is known at every moment. The cards compare **every
  beam-on snapshot** with the plan at the MU delivered so far (MLC max, RMS and 95th percentile;
  gantry; MU delivered vs planned), against the tolerances in Settings if set. The leaf map shows
  actual − plan **at each control point** (actual positions from the least-squares fit the MLC
  rebuild uses), with the gantry and cumulative MU differences beside it. Beam holds are left out.

**Several logs against one plan.** Halcyon and TrueBeam write one log per field, so a whole plan
is checked with all its logs together: tick them in Open logs and press **Compare with plan…**
(or *Compare with…* on a ticked log), or add them on the page with **Add logs…** or by dropping
them on A (✕ leaves one out). Every field of every log is compared with its beam as above, and
the page adds:
* **Beams of the plan**: for every treatment beam, which logs delivered it, how many of its
  control points were delivered, MU planned and delivered, and a status: *Complete*, *Complete
  (2 logs)* (a delivery interrupted and resumed in another log: the two parts together cover the
  beam), *Partial: control points 87-179 not delivered*, *Delivered more than once* or *Not
  delivered*;
* a **Beams** card (e.g. *3 of 3 complete*), and the MU card against the plan's total MU;
* identity log by log (a warning names any log of another patient or plan).

Folded below: the per-field table (control points covered, MU plan / log planned / delivered,
gantry, collimator, plan check, MLC and gantry statistics), the plan-check map and the full
report. A log that covers part of a beam (an interrupted delivery resumed in another log) is
aligned on the plan control points it covers and marked *partial*. **Save report…** writes
`plan_comparison_report.txt` and, per field, a table and a figure by control point. Supported:
photon RT Plans for the Halcyon / Ethos SX2 and the TrueBeam Millennium 120 / HD120 MLCs. For
TrueBeam the **jaws** are compared too (the plan's X / ASYMX and Y / ASYMY against the log's X1, X2,
Y1, Y2, jaw tracking included): in the plan check, a Jaws card and the per-field table.

**Step-and-shoot plans** (control points with no MU between them, while the leaves move to the
next segment with the beam off): a snapshot at such a transition is compared with the whole move,
not one end of it, and the control-point view follows the log's control-point counter there, so a
transition isn't counted as an error.

**Rebuild Eclipse MLC** writes, for each field, the Eclipse MLC file of the leaf positions as
delivered. It works on the ticked logs (**Rebuild MLC…** under the list), or on the shown log
(**Rebuild Eclipse MLC…** on its page; if that log is ticked, all the ticked logs).
1. The fields are found automatically and listed by delivery: one box per plan and day, its
   fields in the order delivered. A plan delivered as one log per field and a plan delivered as one
   log with several fields look the same; each field says where it came from ("Own log" or
   "Field 2 of 3 in one log", the time and the file). A field found in two logs of one delivery,
   usually one resumed after an interruption, is flagged; each part gets its own file. Logs that
   can't be rebuilt are listed under **Not included** with the reason. Untick any field you don't
   want, or a whole delivery with its box's tick.
2. Choose where to save: next to each log, or one other folder (refused if two logs have the same
   file name, since their files would overwrite each other).
3. **Advanced** (folded) holds the method options. The defaults are the log's **expected
   (planned)** leaf positions, placed between control points by the **log's control point**;
   actual (as delivered) positions and the delivered-MU axis are the alternatives. **Use Eclipse exports**,
   off by default, makes the file keep an Eclipse export's header, meterset weights, jaws and
   angles; the exports are matched to the fields by control points and gantry angle.
4. **Also save each field's QA report** (off by default) writes `_report.txt` beside each MLC
   file; the report is in **Details…** either way.

Each field gets a status:
* **Ready to import:** no leaf-gap problem left, gantry rebuilt cleanly, every control point had
  data;
* **Check first:** written, with the reasons listed;
* **Failed:** nothing written, with the reason.

Each result shows delivered vs planned (for information), the leaf-gap rules and the gantry.
**Details…** opens the field in a window of its own: status and what to check, the QA report's
numbers as cards (delivered vs planned, leaf-gap rules, gantry, control points, MU, snapshots
used, how it was built, and the Eclipse export check when one was used), then the difference map,
a leaf-by-leaf view and the full report. **‹ ›** step through the fields of the rebuild.

**Export** works on the ticked logs (or the shown one), wherever they are:
* **What to write:** v4.0 `.bin`, CSV, full dump CSV and/or raw dump text, each with its own options.
* **v4.0 header** (every log): machine **TrueBeam (0)** (default) or **Halcyon (1)**; serial
  number **removed** (default), kept or changed; couch rotation, pitch and roll **removed**
  (default) or kept.
* **Header details…** (one v5.1 log only) changes the patient ID, plan name, plan UID and field
  (beam / subbeam) names written to the v4.0 file. Each shows the value in the log beside the one
  to write; anything not changed is copied exactly. Renaming field 1 also changes the header's
  BeamName line, which holds the first field's name. The original log is never changed, and the
  CSV and dump exports are written from it.
* **Where:** one folder for all, or next to each log in a `converted` subfolder.
* Progress is shown per log. **Also save a run log** (off by default) writes
  `TrajectoryLogConversion_<date_time>.log` in each output folder.

**Scrolling and zooming.** Wherever the mouse is, exactly one thing scrolls:
* on a page (log, compare, rebuild) and in the Export and Header details windows, tables and
  texts are shown at full length with no scroll bar of their own, so the wheel always scrolls
  the page, whether the mouse is over a table or not;
* in the File comparison window, the tables fill the window and nothing around them scrolls, so
  the wheel scrolls the table under the mouse (drag the bar between the two tables to share the
  room differently);
* **Shift + wheel** scrolls a table that is wider than its space sideways;
* **Ctrl + wheel** zooms a chart on a page (the page doesn't move); drag pans, double-click goes
  back to the full view. Right-click → *Open in New Window* shows a chart in a window of its own,
  where the wheel alone zooms (as in the Rebuild details window).
* **Data cursor:** right-click any chart → *Show data cursor* to see the value under the mouse:
  on a line, the nearest point (marked with a ring), its series and its x and y; on an MLC map,
  the cell's value with its x (time or control point) and y (leaf number, or leaf pair and bank);
  on the RMS-per-leaf bars, the leaf and its value. It is one setting for every chart, remembered
  between sessions; *Hide data cursor* turns it off.

**Angles: IEC 61217 or Varian Standard.** The **Angles** drop-down at the top of the window (also
in Settings) sets how gantry and collimator angles are shown: in the axis charts, the field and
beam-hold tables, the Compare charts and tables, the Rebuild page and the details windows.
**IEC 61217 is the default.** A log stores its angles in the scale its header names (Halcyon:
machine scale, i.e. Varian Standard), and the two are related by IEC = (180 − Varian) mod 360,
the direction reversed, so a difference only changes sign. This is the relation the MLC rebuild
has always used, checked against Eclipse exports. Couch rotation, pitch, roll and couch / jaw
positions are shown as recorded (labelled so). Nothing written to files changes: exports keep
the log's values, Eclipse MLC files are always IEC 61217, and Compare's report text is in the
log's own scale (its header says which); Save report…'s figure follows the setting.

**Dates** are shown and written in the New Zealand format, dd/MM/yyyy with 24-hour times,
whatever the PC's regional settings (the date pickers too).

**Logs.** Each app keeps a log of what it did and of every error, in a **`Logs` folder beside the
app** (or the folder set in Settings), so all the logs of a deployed copy are in one place:
* **What:** each start (version, user, computer, Windows, .NET); the main app also logs the logs
  opened, comparisons (delivery, file, plan) with their verdicts, exports and rebuilds log by
  log and field by field, reports saved and settings changed; the converter logs each conversion
  (where from, the filter, where to, the options, what was left out and why) and every log's
  result, and settings changed.
* **Entries** read `dd/MM/yyyy HH:mm:ss.fff  LEVEL  message` (DEBUG, INFO, WARN, ERROR). Every error that
  is caught anywhere in the apps is logged with:
  * what was being done (e.g. *While: Convert to v4.0 › Write the v4.0 log*) and its context
    (the log, the target file, the output folder, the options);
  * the exception in full: type, message, every inner exception and the stack trace with source
    line numbers (the `.pdb` files are deployed with the apps);
  * the Windows error code in words (e.g. *5: access denied*, *32: the file is open in another
    program*, *53: the network path was not found*);
  * for a file or folder problem, a check of each path involved, as the user running the app:
    does it exist, its size and date, read-only or not, and whether this user can list its
    folder. The checks only read: nothing is written to find out (a test file would be left behind
    where deletes aren't allowed, and creating one says nothing about overwriting or deleting).

  File operations say which file and which step failed (e.g. *Could not write X (while trying to
  write 3,957,922 bytes to X)*), and the message on screen says the details are in the log.
* **Debug logging**, for finding a problem, is off by default. In Settings › Logs (behind the
  lock, for everyone) it can be turned on **for 1 day, for 7 days or until turned off**; it turns
  itself off when the time is up, so it can't be left on by accident. For one user's run only,
  start the app with `--debug` (or set `TRAJECTORYLOGTOOLS_DEBUG=1`). While it is on, the log
  also has DEBUG entries:
  * at start: the environment (Windows, .NET, 64-bit or not, culture, time zone, memory, the
    command line, the app, current and log folders with their permissions) and the settings
    files as they are;
  * every operation as it begins and ends, with its context and how long it took (*Begin: Read a
    log* … *End: Read a log (84 ms)*);
  * the detail at the main steps: the converter's list (inputs, filter, how long it took) and
    each log's decision (to convert, already converted, damaged, …); each `.bin` file seen while
    searching a folder and whether it was kept or left out (outside the period or times of day,
    in the output folder), with the date used; each log read (version, size, snapshots, axes,
    fields, machine, MLC model and leaves); each RT Plan read (beams, control points, MU); each
    file written and read back, with the time; in a plan comparison, which plan beam each field
    was matched to and how, the control points covered and the differences;
  * **every exception as it is thrown**, also those caught and dealt with without a message (the
    first 500 of a run), which shows problems that are otherwise handled quietly;
  * the thread (`[T12]`) after the level on every entry, to follow work done in the background.

  The logs grow much faster while it is on.
* **One file per user, computer and day:** `<app>_<yyyy-MM-dd>_<user>_<computer>.log`, e.g.
  `TrajectoryLogConverter_2026-11-14_huntelersn_WS042.log`. Users never write to the same file;
  the same user with the app open twice waits up to a second for the file.
* **Old logs are deleted** when an app starts (in the background): its own logs last written
  more than the retention period ago, 1 month by default (Settings: 1 week to 1 year). Only files
  named as above are touched; a file that is open, already gone or not this user's to delete is
  skipped and left for a later start.
* **Permissions:** everyone using the app needs write access (Modify) to the log folder; the app's
  own folder can stay read-only. If the folder can't be written to, the log goes to the user's
  `%LocalAppData%\TrajectoryLogTools\Logs` instead and Settings says so. Logs can hold patient IDs
  (in file names and messages), and in a shared folder everyone with access can read them.
* **Settings for everyone are locked:** settings that apply to everyone using a copy of an app
  (all of the converter's Settings; the main app's Logs section) are greyed out until **Unlock to
  edit** is pressed, so they aren't changed by accident. Unlocking is logged; if this user can't
  save them (the app's folder isn't writable for them), Save says so. The converter's Save works
  only while unlocked; the main app's personal settings (theme, angles, tolerances) are never locked.
* **Settings:** the converter keeps the log folder, retention and debug logging in its settings file; the main
  app in `TrajectoryLogTools.settings.json` beside it (for everyone; the rest of its settings are
  per user). *Open* in Settings opens the folder.

**Settings** (gear icon): theme (light by default, dark, or follow Windows; ◐ toggles), applied when you press Save, optional Compare
tolerances, and clearing the recent logs list. They are saved per user in
`%AppData%\TrajectoryLogTools\settings.json`.

The app opens no ESAPI session and needs no Eclipse login or script approval. It only reads and
writes files.

## Trajectory Log Converter

`TrajectoryLogConverter.exe`, started from Eclipse by `LaunchTrajectoryLogConverter.cs`, converts
v5.1 logs to v4.0 and nothing else:
* **From:** the logs in the default input folder (optionally with subfolders), filtered by when
  they were treated, as in Add from folder: a period (start date and time to end date and time)
  and / or times of day on every day. Or **chosen files**: *Choose files…* selects one or more logs
  at once (Ctrl or Shift + click), *Add files…* adds more (e.g. from another folder), *Clear*
  starts again, and logs dropped on the window are added too. Chosen files aren't filtered (a kV
  imaging log you pick is converted); when they come from more than one folder, the list shows each
  one's folder, and two with the same file name can't both go to the output folder.
* **The list** shows, compactly, every log that will be converted (treated, patient · plan ·
  fields, file, subfolder), each with a tick to leave it out, and a count. Logs that won't be
  converted are hidden unless asked for, with the reason: already v4.0, already in the output
  folder, same file name as another log in the list, can't be read,
  the output folder is the log's own folder, or a kV imaging (CBCT) log. A log whose file in the
  output folder is **damaged** (no "VOSTL" signature, a size other than its header says, or a
  checksum (CRC) that doesn't match its contents, which catches corruption anywhere in the file) is
  listed and ticked as *Damaged: will redo*. Converting it again leaves the damaged file and writes
  a **new file** with the attempt number after the name, e.g. `…_20261202083502_2.bin`, then `_3`,
  … (without *Replace*, which would rewrite every log already converted). A program watching the
  folder that picks a file up once and doesn't notice it change (e.g. Mobius) sees the new file.
  The converter never deletes, so the damaged file **stays beside the new one**: such a program
  sees both and may already have read (or rejected) the damaged one. Whoever looks after it
  should know to expect the numbered file for the same treatment, and that the one with the
  highest number is the good copy; the app log names both. Removing the damaged file is left to
  someone allowed to delete in that folder. A log counts as converted when its file, or any numbered attempt at it, is whole, so it isn't
  written again on the next listing. A file that is only **open in another program** (e.g. being
  read by Mobius) can't be checked; it is listed as *In use: can't check*, not ticked and never
  called damaged, so it isn't written again as a needless numbered copy. The checksum needs the whole file, so each file is read once
  per session and checked again only when its size or time changes.
* **Leave out kV imaging (CBCT) logs** (on by default; the default is in Settings): a log with no
  planned MU (every field's MU and the metadata's Original MU are 0) whose energy is kV (Halcyon
  writes `Energy: 0k`) or whose plan, beam or field name contains "CBCT". A treatment log always
  has planned MU, so it is never left out by this. A CBCT log chosen with *Choose file…* is still
  converted (marked as one).
* **Expand list** (above the list) hides From and To so the list fills the window, for reviewing a
  long list; *Show From / To* (or Esc) brings them back.
* **To:** the default output folder, each log keeping its file name. *Replace logs already in
  the output folder* is off by default.
* **How files are written** (both apps: v4.0 / v5.1 logs, CSVs, dumps): directly under their own
  name, so it works in a folder where users can create and write files but not rename or delete
  them (Write without Modify, as a drop folder often is). Safeguards: a file is only created if it
  isn't there yet (unless *Replace*, which overwrites it in place); it is locked while being
  written, so nothing else can open it half-written; it is written through and flushed to the
  disk or server; then it is read back and compared byte for byte. If it doesn't read back the
  same, it is written again and checked again: by the converter as a new file (`…_2.bin`, see
  above), by the main app in place (that needs only write access). The log is then *Converted
  (retried)*, with what the first read-back was (e.g. "read back as zeros") and the file it is in.
  If the second write doesn't read back the same either, it fails (*Failed: read-back mismatch*)
  and the files are left where they are, damaged; the app log says what was read back (all zeros,
  or which bytes differ). **Nothing is ever deleted**: a drop folder may not allow it, and some shares
  report a delete as done without doing it. A file that can't be read back (no read permission) is
  reported as written but not checked.
* **Converting:** From and To fold to one line (where from, the filter, where to), so the list
  has the room. A thin bar runs across above the buttons and the status sits beside them:
  "Converting 3 of 7… 43 % · 2 converted · 0 failed" (the tooltip names the file). The list keeps
  the current log in view and highlighted, and each row's status goes Waiting → Converting… →
  Converted (or Failed, with the reason). The ticks and Settings are locked meanwhile. The window
  title ("Converting 3/7 – …") and the taskbar button show the progress too. **Cancel** stops
  after the log being converted (it is finished first, so no file is left half-written); the
  rest are marked *Not converted (cancelled)*.
* **Finished:** the button row turns green ("Finished: 7 logs converted · in 0:42"), red when any
  failed ("Finished: 5 converted, 2 failed", with *Show failed*, which lists only those; the
  tooltip has the app log's path) or grey when cancelled. The taskbar button turns red if any
  failed, and flashes if the window isn't in front. From and To stay folded until **Edit** or ✕
  (or a change such as a tick) closes the result.
* **Failures and retrying:** a failed log's status says why in a few words (*Failed: read-back
  mismatch*, *access denied*, *file in use*, *network path not found*, …). Selecting the row shows
  the full message under it, with **Copy** and **Retry this log**. After a conversion with
  failures the main button becomes **↻ Retry N failed**: it converts just those again, as new
  numbered files where they left a damaged one (no *Replace* needed, the good files aren't
  touched). The output folder is checked again first, so a log whose file is there and whole by
  then (e.g. another copy of the app wrote it) is skipped, not replaced, unless the conversion
  was with *Replace*; one still in use says so. The result is updated
  ("Finished: 16 logs converted · 1 on retry"). If the app was closed instead, the next listing
  shows the log as *Damaged: will redo*.
* **What is written:** the v4.0 log only, always the same way: machine specifier TrueBeam (0),
  serial number removed, couch axes kept, everything else in the header (patient, plan, field
  names, metadata) as it is. No time-axis file, CSV or run log.

**Settings** holds the default input and output folders (and *include subfolders*, *leave out
kV imaging logs*) and the filter and list the window opens with: by default **only logs treated
today, 00:00 to 23:59**; the period can be today, today and yesterday, or the last 3, 7, 14 or 30
days, with its start and end times; times of day on every day (off by default); *replace logs
already in the output folder* and *show the logs that won't be converted* (both off). They are
saved in `TrajectoryLogConverter.settings.json` **in the app's folder**, so everyone using that
copy gets the same folders; whoever changes them needs write access to the folder. A folder
chosen in the main window is for that session only (*Back to the default folder* returns).
Publishing doesn't overwrite the settings file. Example:

```json
{
  "InputFolder": "\\\\server\\Halcyon\\TrajectoryLogs",
  "OutputFolder": "\\\\server\\Halcyon\\TrajectoryLogs v4",
  "IncludeSubfolders": false,
  "LeaveOutImaging": true,
  "UsePeriod": true, "PeriodDays": 1, "PeriodFrom": "00:00", "PeriodTo": "23:59",
  "UseTimeOfDay": false, "DayFrom": "08:00", "DayTo": "17:00",
  "Overwrite": false, "ShowSkipped": false,
  "LogFolder": "", "LogRetentionDays": 30,
  "DebugLoggingUntil": null
}
```

It is published into its own folder, `Deploy\TrajectoryLogConverter\`, which has its own runtime
and shares nothing with Trajectory Log Tools. Publishing Trajectory Log Tools publishes it too. To
publish only the converter: `dotnet publish src/TrajectoryLogTools.Converter -p:PublishProfile=Deploy`.

**Icons:** both exes carry an icon (blue: Trajectory Log Tools; orange: the converter), drawn by
`scripts/make_icons.py`.

## Requirements

| To | You need |
|---|---|
| **Run** (Eclipse workstations) | Windows 10 1607 / Windows Server 2016 or later, 64-bit. **Nothing to install**: the published folder is self-contained (it carries its own .NET 10 runtime). |
| **Build in Visual Studio** | **Visual Studio 2026** (version 18) with the *.NET desktop development* workload. Visual Studio 2022 can't target .NET 10 ([Microsoft: SDK / Visual Studio versions](https://learn.microsoft.com/en-us/dotnet/core/porting/versioning-sdk-msbuild-vs)). |
| **Build in VS Code** | The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and the **C#** extension (`ms-dotnettools.csharp`; VS Code offers it when the folder is opened). |

The first build downloads packages from nuget.org. `global.json` asks for a .NET 10 SDK (10.0.100 or later).

## Build, test, publish

| | Visual Studio | VS Code | Command line |
|---|---|---|---|
| Build | **Build > Build Solution** | **Ctrl+Shift+B** | `dotnet build TrajectoryLogTools.sln` |
| Run / debug the GUI | **F5** (TrajectoryLogTools.App is the startup project) | **F5** > *GUI* | `dotnet run --project src/TrajectoryLogTools.App` |
| Tests | **Test > Run All Tests** | **Run Task** > *test* | `dotnet test tests/TrajectoryLogTools.Tests` |
| Tests with coverage | | **Run Task** > *test with coverage* | `dotnet test tests/TrajectoryLogTools.Tests --collect:"XPlat Code Coverage" --settings tests/coverage.runsettings` |
| Publish (deploy folder) | Right-click **TrajectoryLogTools.App > Publish** > *Deploy* > **Publish** | **Run Task** > *publish* | `dotnet publish src/TrajectoryLogTools.App -p:PublishProfile=Deploy` or `scripts\publish.ps1` |

**Before deploying a new version, run the tests.** One of them is a safety check on the
converter's output: `V4OutputGoldenTests` converts a set of v5.1 logs (simulated VMAT and IMRT
deliveries, and a whole machine-style log) the way the converter app does, and checks that each
v4.0 file written is **byte for byte** what the released version 1.1.3 wrote (SHA-256 in
`tests/TrajectoryLogTools.Tests/Golden/v4_sha256.txt`). It also checks that a write retried as a new
file (`…_2.bin`) and a damaged file redone hold exactly the same bytes. If it fails, the
converter's output has changed: don't deploy until the change is understood. Only update the
hashes for an intended change that has been checked, e.g. by having the receiving software
analyse the new output, and say why in the commit. (To make them again: set
`TLT_WRITE_V4_GOLDEN` to a file and run that test; it writes the hashes instead of checking them.)

Publishing writes two separate folders. Each is self-contained (its own copy of the .NET 10
runtime), so either one can be deployed, moved or removed without the other:

```
Deploy\TrajectoryLogTools\             (about 180 MB)
  TrajectoryLogTools.exe              the application
  TrajectoryLogCli.exe                the command-line tool
  LaunchTrajectoryLogTools.cs         the Eclipse launcher script for the application
  *.dll                               the .NET 10 runtime and libraries - keep everything together
Deploy\TrajectoryLogConverter\         (about 160 MB)
  TrajectoryLogConverter.exe          the v5.1 -> v4.0 converter
  LaunchTrajectoryLogConverter.cs     the Eclipse launcher script for the converter
  TrajectoryLogConverter.settings.json  its default folders (written by Settings, kept on redeploy)
  *.dll                               its own .NET 10 runtime and libraries
```

It is a self-contained **folder**, not a single-file exe. A single-file WPF app unpacks native
DLLs to `%TEMP%` when it first starts, and application whitelisting on clinical PCs and Citrix
servers often blocks that. To publish straight to a share, use
`scripts\publish.ps1 -DeployDir \\server\ESAPI\TrajectoryLogTools` or the VS Code task *publish to folder*;
the converter then goes to `\\server\ESAPI\TrajectoryLogConverter` (beside it).

**Version number:** set `<Version>` in `Directory.Build.props` (all projects share it) and commit
it before publishing; `-p:Version=1.2.0` on the publish command overrides it for one build. Both
apps show it in the title bar (e.g. *Trajectory Log Tools 1.2.0*) and, with the git commit the build
came from, on the line at the bottom of the window (e.g. *Version 1.2.0+aeaf93d*); the error log
records the same. Each exe's file properties carry it too.

The `.vscode` folder has tasks for: build, release build, CLI-only build, clean, rebuild,
publish, publish to folder, tests, tests with coverage, the CLI commands, the round-trip test
and golden-file regeneration. It also has debug configurations (GUI, GUI pre-filled as from
Eclipse, and the CLI commands). In Visual Studio, `Properties/launchSettings.json` adds a
pre-filled GUI profile.

The GUI builds on Linux and macOS too (`EnableWindowsTargeting`), but it runs on Windows only. The libraries, the CLI and the tests run on any OS.

## Launching from Eclipse

Eclipse runs scripts in-process on .NET Framework 4.8, so the launcher stays a 4.8 single-file
script. It starts `TrajectoryLogTools.exe` as a separate process, which is why the application
can be .NET 10.

1. Publish, and copy the whole `Deploy\TrajectoryLogTools` folder to a location the Eclipse
   workstations (or the Citrix servers Eclipse runs on) can read.
2. Edit the constants at the top of `LaunchTrajectoryLogTools.cs`: `ExePath` (required), and
   optionally `StartFolder`, the folder the Open dialogs start in.
3. Copy the script into your Eclipse scripts folder (e.g. `\\<server>\va_data$\ProgramData\Vision\PublishedScripts`)
   and run it from **Tools > Scripts**.
4. For the converter, the same with `LaunchTrajectoryLogConverter.cs` (its `ExePath` points to
   `TrajectoryLogConverter.exe` in the deployed `TrajectoryLogConverter` folder, copied whole like
   the first). Then open it once and set the default folders in **Settings**.

The first time, check the line at the bottom of the window. It shows the app's version, the Windows version, the
.NET runtime and the folder the app runs from. If the app doesn't start, the usual cause is
application whitelisting (AppLocker / WDAC); ask IT to allow the deployed folder.

The application's own arguments, all optional: log files to open (`.bin` or `.csv`), a folder
to add from, and `--start-folder <folder>` for the Open dialogs. Arguments of earlier versions
(`--input`, `--output`, `--mode`, `--tab`) are still accepted.

## Command-line tool

The first five commands do what the app does, with the same options, defaults and output files
(they call the same code):

```
TrajectoryLogCli export <log | folder> ... [-o <folder>] [--v4] [--csv] [--full-csv] [--dump]
                        [--machine truebeam|halcyon] [--serial remove|keep] [--new-serial <text>] [--couch remove|keep] [--save-time]
                        [--patient-id <text>] [--plan-name <text>] [--plan-uid <text>] [--field-name N=NAME ...]   (one log)
                        [--no-mlc] [--actual-only]
TrajectoryLogCli compare-deliveries <logA> <logB> [-o <folder>] [--no-plot]
TrajectoryLogCli compare-plan <log.bin | log.csv> ... <plan.dcm> [-o <folder>] [--no-plot]
TrajectoryLogCli compare-files <a.bin | folderA> <b.bin | folderB> [--ignore-version] [--tolerance x] [--max-diffs n]
TrajectoryLogCli rebuild-mlc <log | folder> ... [-o <folder>] [-e export.csv ...] [--positions actual|expected] [--axis mu|cp]
                        [--gantry plan|actual] [--min-gap <mm>] [--include-hold] [--field n,m] [--verbose]
```

* `export` defaults as the Export window: v4.0 only, next to each log in a `converted` subfolder
  (with `-o`, one folder); machine TrueBeam, serial removed, couch axes removed; `--run-log`
  also saves a run log.
  The header details change one log at a time; renaming field 1 also sets the header's BeamName.
* `rebuild-mlc` works as the Rebuild page: any number of logs, every field (or `--field`), next to
  each log or in one folder; Eclipse exports are matched to the fields by control points and
  gantry angle, so their order doesn't matter. It prints each field's status. Defaults as the
  app: expected positions, control-point axis, no report files (`--report` saves them).
  `reconstruct-mlc` keeps LogToEclipseMlc's method defaults (actual, MU axis); like every command
  it writes report files only when asked (`--save-report` or `--report <file>`).
* `compare-plan` works as the Compare page with a plan as B, for one log or several (the plan is
  the DICOM file, the rest are logs): it prints the report, and with `-o` also writes the report,
  a table and a figure per field. Exit code 1 when a field can't be compared, the plan check
  differs, the patient or plan UID differ, or (several logs) a beam isn't delivered completely, once.

The original commands do one kind of output per run and are kept for scripts:

```
TrajectoryLogCli to-v4   <input.bin | folder> [-o <file|folder>] [--keep-machine-info] [--time-csv] [--drop-couch-rotations] [--axis-scale 1|2|3]
                         [--machine truebeam|halcyon] [--keep-serial | --serial <text>] [--set-meta "KEY=VALUE" ...] [--subbeam-name N=NAME ...]
TrajectoryLogCli to-csv  <input.bin | folder> [-o <folder>] [--no-mlc] [--actual-only] [--full]
TrajectoryLogCli dump    <input.bin | folder> [-o <folder>]
TrajectoryLogCli compare-delivery <logA> <logB> [-o <folder>] [--no-plot] [--keep-first-snapshot]
TrajectoryLogCli reconstruct-mlc  <log.bin | log.csv> [-o out.csv] [-t template.csv ...] [--positions actual|expected]
                                  [--axis mu|cp] [--gantry plan|actual] [--include-hold] [--subbeam all|n|n,m]
                                  [--mlc-model SX2] [--scale auto|varian|iec] [--min-gap 0.5] [--save-report | --report file]
TrajectoryLogCli to-v5   <input.bin | folder> [-o <file|folder>] [--time-from <csv>] [--start-time hh:mm:ss] [--serial <text>] [--add-couch-rotations]
TrajectoryLogCli version <input.bin | folder> [--expect 4.0|5.1]
TrajectoryLogCli compare <a.bin | folderA> <b.bin | folderB> [--ignore-version] [--tolerance x] [--max-diffs n]
Common: --overwrite, --ignore-crc.   Exit code: 0 OK, 1 failure / difference, 2 bad arguments.
```

`TrajectoryLogCli` with no arguments prints the full help. The conversion commands and their
options are unchanged from `HalcyonTrajectoryLogTool`; see [docs/engine-notes.md](docs/engine-notes.md)
for what each conversion does. The analysis commands take the options of the scripts they
replace, with two changes:

* `--scale` defaults to `auto`: the angle scale is read from the `.bin` header.
* `--mlc-model` and `--min-gap` default to the log's MLC.

`scripts\RoundTripTest.ps1` converts each log to the other version and back and compares the
result with the original; every log should come back byte-for-byte identical.

## Changes from the original tools

The numbers are the same as the originals produced: the golden tests check this, see
[reference/README.md](reference/README.md). What differs:

* **Beam on** means the dose servo is not in *Hold*. This only matters for the Service-mode states
  *Freeze* and *Disabled* ([details](docs/engine-notes.md#beam-on)).
* **MLC reconstruction**:
  * reads the angle scale from the log header;
  * refuses a log whose MLC it doesn't know (see below) instead of assuming SX2;
  * can write to any output folder;
  * in the GUI, matches templates to fields automatically.
* **Delivery comparison** accepts `.bin` logs directly. The figure is drawn with ScottPlot
  instead of matplotlib (same layout), with its colour scale fitted to the data rather than fixed
  at ±0.2 mm.
* **Raw dump** is part of the converter. It gives the same text as `TrajectoryLogDump`, and
  `to-csv --full` still gives the same dump as CSV.

## Solution layout

```
TrajectoryLogTools.sln
src/
  TrajectoryLogTools.Core       engine: parse, v4.0 <-> v5.1, file compare, CSV and raw dumps, log finder,
                                MLC geometry (net10.0 + net48)
  TrajectoryLogTools.Analysis   DeliveryRecord, DeliveryComparison, MlcReconstruction, TemplateMatcher,
                                RtPlan (DICOM, via fo-dicom) and PlanComparison (net10.0 + net48)
  TrajectoryLogTools.Charts     ScottPlot charts shared by the GUI and the CLI
  TrajectoryLogTools.Cli        TrajectoryLogCli.exe
  TrajectoryLogTools.App        TrajectoryLogTools.exe (WPF, Fluent theme, MVVM)
  TrajectoryLogTools.Converter  TrajectoryLogConverter.exe (WPF): v5.1 -> v4.0 from default folders
  TrajectoryLogTools.Wpf        what the two apps share: styles, converters, time picker, log filter
                                panel, dialogs, error log, NZ dates, wheel scrolling
launcher/                       Eclipse scripts (.NET Framework 4.8, compiled by Eclipse), one per app
tests/TrajectoryLogTools.Tests  xUnit: the converter's 363 tests + analysis, CLI and golden tests
reference/                      the original tools, unchanged, and the golden-file generator
scripts/                        publish.ps1, RoundTripTest.ps1, make_icons.py
docs/engine-notes.md            how the engine converts and exports
```

Core and Analysis also build for .NET Framework 4.8, so they could be used from an ESAPI script
or a 4.8 tool if ever needed.

## TrueBeam

TrueBeam logs (TrueBeam 2.7 MR2 and later, version 4.0) are read, shown and analysed like Halcyon
logs: the log page, Compare, File comparison, Rebuild Eclipse MLC and Compare with plan.

* **MLC**: Millennium 120 and HD120 (the log header's MLC model: 2 and 3; HD120 is defined the
  same way but hasn't been tested with a real HD120 log; 2 carriage values, then
  bank A leaves 1–60, then bank B leaves 1–60). Bank A is X2 (same sign), bank B is X1 (sign
  flipped), leaf n is pair n from Y = −200 mm — checked against RT Plans of TrueBeam deliveries:
  the log's planned leaf positions equal the plan's at the control points.
* **Jaws**: X1 and Y1 are positive when open in the log (machine scale), negative in IEC 61217;
  checked the same way. Compared with the plan in Compare with plan; an MLC rebuilt without an
  Eclipse export takes the log's planned jaws at each control point (Halcyon has none: ±140 mm).
* **Rebuild**: without an Eclipse export, the file's *MLC Model* line is `Millennium 120` (as
  Eclipse writes it: checked against an Eclipse export of a TrueBeam beam, whose values and layout
  the rebuilt file matches) or `HD120` (not checked: no HD120 machine here; give an Eclipse export,
  *Use Eclipse exports*, which copies its header, until one has been compared).
* **Method check** (with an Eclipse export): the log's planned leaf positions are compared with the
  export between control points, where they lie on its lines; at the control points the machine
  rounds the corners where a leaf turns back (~0.1 mm on TrueBeam), which is normal. The QA report
  still lists the difference at the control points.
* **Converter / Export to v4.0**: TrueBeam logs are already v4.0 (listed as such); the v5.1 →
  v4.0 conversion is for Halcyon / Ethos logs.
* **Not yet**: version 3.0 logs (TrueBeam before 2.7 MR2); the couch angle against the plan;
  logs recorded in the IEC scale (axis scale 2), whose jaw convention hasn't been checked;
  tracking axes 60–64.
