# Prod privacy baseline (locked)

Prod IPbind's privacy wording is baseline-locked and must not change by accident.
Since prod 2.3.166 it says the counter keeps the country and region, because the prod Worker now counts both (Andy OK, Dec 27 2026). Before that it was the prod 2.3.148 wording, which named only the country (captured from main 98c1492).

- `privacy.txt`: `installer/privacy.txt` byte for byte (installer privacy page, and the in-app privacy dialog via the `IPbind.privacy.txt` resource).
- `about.txt`: the About privacy note, `AboutForm.PrivacyText(false)` (`PrivacyLine1` + CRLF + `PrivacyLine2`), UTF-8, no trailing newline.
- `installer-page.txt`: the prod installer's privacy page settings after ISPP (`/DChannel=prod`).

`.github/test/check-prod-privacy.ps1` runs in build.yml ("Prod privacy guard") on every push and PR, against the real prod build (IPbind.exe from `Build-Exe.ps1`, channel prod, and `installer/IPbind.iss` preprocessed for prod). It fails if any of the three texts differs from this baseline, if the About note or privacy text does not say "country and region", if it uses older wording that leaves out the region, or if it contains Beta-only wording ("IPbind Beta").

The Beta keeps its own privacy page in `installer/privacy-beta.txt` (it also names the Beta Worker and the Beta refresh download). Since prod 2.3.166 the prod About note uses the same country and region wording as `AboutForm.PrivacyLine2Beta`.

## Changing prod wording on purpose

Only with Andy's explicit OK, in the same commit as the text change:
1. Edit `installer/privacy.txt` and/or `PrivacyLine1`/`PrivacyLine2` in IPbind.cs.
2. Copy the new bytes here (`privacy.txt`, `about.txt`, `installer-page.txt`) and update the hashes below.
3. Say "prod privacy baseline update: <reason, Andy's OK>" in the commit message and the handoff.
The disclosure check stays on regardless: prod must say "country and region" and must not use older wording that leaves out the region or carry Beta-only wording.

Done at the prod 2.3.166 promotion (Dec 27 2026, Andy OK): prod privacy wording now names country and region, matching the upgraded prod Worker.

SHA-256 (prod 2.3.166):
- privacy.txt `dc6cfd424daef9512de557ac57b608acfc53d569aed1ea1157819d7fd9b608ab`
- about.txt `cbaa7b8f9f30c58b3db1e4b74d11fc54d2bdbe7351e99d47cda7851efe3e1113`
- installer-page.txt `676cb8427055a22b3e9b17acbcdf1e52c982ad2e98642a68d087529c3112f3b4`
