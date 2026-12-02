# Prod privacy baseline (locked)

Prod IPbind's privacy wording is country-only and must not change by accident.
These files are the prod 2.3.148 wording, captured from main 98c1492:

- `privacy.txt`: `installer/privacy.txt` byte for byte (installer privacy page, and the in-app privacy dialog via the `IPbind.privacy.txt` resource).
- `about.txt`: the About privacy note, `AboutForm.PrivacyText(false)` (`PrivacyLine1` + CRLF + `PrivacyLine2`), UTF-8, no trailing newline.
- `installer-page.txt`: the prod installer's privacy page settings after ISPP (`/DChannel=prod`).

`.github/test/check-prod-privacy.ps1` runs in build.yml ("Prod privacy guard") on every push and PR, against the real prod build (IPbind.exe from `Build-Exe.ps1`, channel prod, and `installer/IPbind.iss` preprocessed for prod). It fails if any of the three texts differs from this baseline or mentions state, province, or region.

Beta wording lives only in `installer/privacy-beta.txt` and `AboutForm.PrivacyLine2Beta` (used only when `BuildInfo.IsBeta`), so merging the Beta into main can't change prod text.

## Changing prod wording on purpose

Only with Andy's explicit OK, in the same commit as the text change:
1. Edit `installer/privacy.txt` and/or `PrivacyLine1`/`PrivacyLine2` in IPbind.cs.
2. Copy the new bytes here (`privacy.txt`, `about.txt`, `installer-page.txt`) and update the hashes below.
3. Say "prod privacy baseline update: <reason, Andy's OK>" in the commit message and the handoff.
The state/province/region check stays on regardless: prod must stay country-only.

Planned: at the prod promotion, if gilfoyle M2's accuracy fix needs prod wording, it is the only allowed change (still country-only). With 2.3.156's refresh gate (no refresh download when the launch check is off), the current prod text is accurate and no change is planned.

SHA-256 (prod 2.3.148):
- privacy.txt `bf564e53c612cf99f6ece775ce47ab9c437cdf8edaf3de688f21871716fb3128`
- about.txt `fd7b17e6b06597adfeb6532576b00d8388ca27813d5e33c82964f80e6253f87b`
- installer-page.txt `676cb8427055a22b3e9b17acbcdf1e52c982ad2e98642a68d087529c3112f3b4`
