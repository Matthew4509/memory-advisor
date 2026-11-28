# Memory Advisor

A real Windows tool that changes your page file and increases your virtual memory. It's ideal as a prank: it really "downloads more RAM" by enlarging the page file, then tells you the honest truth about what you got. It also roasts old PCs.

## What it does

- **Download More RAM:** analyses your PC slot by slot, tells you how much you can "download", then really increases your virtual memory. It takes one minute per GB "because the RAM cloud is busy". The wait is really a speed test of your drive and RAM.
- **The honest reveal:** shows your real RAM against your drive, measured on your own PC, so you see how much slower "downloaded" RAM is.
- **Roast my PC:** makes fun of old processors, old RAM, spinning drives and full disks. Every joke comes with the real fact and a fix.
- **Real advice:** shows your RAM, slots, drives and virtual memory, whether you can upgrade, and what to buy. Shopping buttons follow your Windows country setting, and you can copy the search words into any shop.

## Screenshots

Screens from made-up sample PCs, taken in preview mode (nothing changed).

**Home: one button to start**

![Home screen with the Analyse button](docs/screenshots/home.png)

**Analyse: checks your PC slot by slot**

![Scan listing processor, slots, sticks and drives](docs/screenshots/analyse-scan.png)

**The verdict, the "download", and the honest reveal**

![Verdict: you can download up to 32 GB now](docs/screenshots/verdict.png)
![Downloading RAM, gigabyte 1 of 4, with the drive's real speed](docs/screenshots/downloading.png)
![Reveal: your new RAM is about 1,360 times slower](docs/screenshots/reveal.png)

**Refusals: a spinning hard drive, and moving to the SSD instead**

![Refused: C: is a mechanical hard drive](docs/screenshots/refused-hard-drive.png)
![It goes on D: (SATA SSD), not on C: because it's a mechanical hard drive](docs/screenshots/moved-to-ssd.png)

**Roast my PC**

![Roast level Charcoal: DDR3, older than GTA V, spinning platter, full disk](docs/screenshots/roast.png)
![Ram Altman wants to know your location](docs/screenshots/roast-ram-hoarder.png)

## Safeguards

Going back to Windows' default is always allowed. Otherwise, Memory Advisor **refuses** to change your virtual memory when:

- **The drive is a mechanical (spinning) hard drive.** It won't make virtual memory bigger there. If you have an SSD, it offers that instead.
- **The drive has less than 20 GB free.**
- **The change would leave too little space.** It always keeps 10% of the drive free (at least 5 GB, at most 15 GB).
- **The drive is removable** (USB, SD or memory card), or Windows can't say which disk it's on.
- **The change would turn virtual memory off**, or isn't a valid page file setting.
- **Your current setting couldn't be put back later.** Then it changes nothing at all.

It **warns and asks first** when:

- **A size would leave less virtual memory than your PC has already needed.** When a fixed size can't safely cover that, it recommends "Let Windows manage all drives" instead.
- **It can't confirm whether the drive is an SSD or a hard drive** (common in virtual machines).

It also:

- Saves your original setting before its first change, where only an administrator can change it.
- Reads the current setting again just before saving, so it never overwrites a change made somewhere else.
- Changes nothing without the Windows admin prompt, and nothing takes effect until you restart.

## Undoing it

- **Back to Windows' default:** Virtual memory tab, choose "Let Windows manage all drives", then click Save change.
- **Back to your original setting:** Tools > Restore original page file setting, or "Undo the download" after a download. This undoes every change Memory Advisor has made, back to how the PC was before its first change.

## Download and run

1. Download `MemoryAdvisor.exe` from the Releases page.
2. Run it. Nothing to install.

Made for Windows 10 and 11. It needs .NET Framework 4.8, which is built into both, and has been tested on Windows 11. The exe isn't signed, so Windows may show "Windows protected your PC": click **More info**, then **Run anyway**.

## Privacy

Memory Advisor doesn't send anything anywhere. Hardware detection and virtual memory work offline. The shopping buttons only open a search in your browser.

## Removing it

Delete the exe. Memory Advisor leaves one small registry key, `HKEY_LOCAL_MACHINE\SOFTWARE\MemoryAdvisor`, which holds your original setting if it ever changed anything. Restore your original setting first if you want it back.

## Build it yourself

Needs the .NET SDK. Run `build.ps1` to build `bin\MemoryAdvisor.exe`, and `tests\run-tests.ps1` to run the tests.

## Use at your own risk

Memory Advisor changes a real Windows setting. It saves your original first and can put it back, but you use it at your own risk. A prank still needs someone with admin rights to approve the Windows admin prompt.

## Licence

MIT: free to use, copy, change and share. See [LICENSE](LICENSE).
