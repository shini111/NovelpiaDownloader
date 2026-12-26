# NovelpiaDownloader

[한국어](README.md)

A tool to download novels from **Novelpia** and save them as **EPUB** or **TXT**.

## Download

Get `NovelpiaDownloader.exe` from the [Releases](https://github.com/CjangCjengh/NovelpiaDownloader/releases) page.

## Usage

1. Run `NovelpiaDownloader.exe`.
2. Select a language from the dropdown at the top.
3. In the **Login** group, choose how to log in.
   - Email account: enter your email and password, then click **Login**.
   - SNS account: obtain your LOGINKEY via the browser's developer tools, enter it in the LOGINKEY field, then click **Login**.
4. Adjust **threads / interval (s) / retry** as needed.
5. In the left **Download** group set:
   - **Novel number**: enter a Novelpia novel URL or novel number.
   - **From Ep. / To Ep.**: check to set a range; leave unchecked for all episodes. BONUS episodes after the final EP are counted as the next numbers after the last EP, so they fall within the range. BONUS episodes inserted mid-story follow the preceding EP's range but do not consume an EP number. Example: last EP is 100, 101 → 1 trailing BONUS, 102 → 2.
   - **Exclude BONUS / Always include BONUS**: force BONUS behavior. **Exclude** never downloads BONUS regardless of range; **Always include** downloads every BONUS regardless of range. Leave both unchecked to follow the range rule above.
   - **Save to**: output folder.
   - **Format**: EPUB / TXT.
6. Click **Download** to download immediately, or **Add to queue** to queue multiple novels, then click **Download** in the right-side list to run the batch.

## Batch list from a text file

Put the full path of a `.txt` file in **Novel number** (one novel number or URL per line) and click **Add to queue**. Every line is queued with the current settings.

## Pacing

**Interval** is the minimum pause between chapter batches. A random 0 to 1 s is added each time, so an interval of 4.0 gives 4 to 5 s. Threads inside a batch start 0.3 to 0.9 s apart. In a queue, a random 10 to 30 s pause is added between novels. Use 1 or 2 threads. An interval of 0 turns the pacing off.

## File names

Queue and list downloads are saved in the **Save to** folder as `<novel number>.epub` (or `.txt`), with `_<from>-<to>` added if you tick the range option. A single **Start** download always opens a Save dialog so you choose the name yourself.

## Failed chapters

A chapter that fails is never skipped: the downloader waits 30 seconds and tries again, for as long as it takes, until it works or you press Stop. The log shows each failed attempt with its reason. The Retry box now only applies to image downloads.

## Ranges and file numbers (old downloader behaviour)

**From Ep.** and **To Ep.** are positions in the novel's chapter list, counted from 1 and inclusive: From 25 To 30 downloads the 25th to the 30th chapter. Inside the EPUB the files are numbered by their position in the full list starting at `chapter0000`, so a range never renumbers them (From 25 gives `chapter0024` onward). **Always include BONUS** adds every BONUS chapter whatever the range, and **Exclude BONUS** skips them all.

## Log files

Everything shown in the log box is also written to `logs\log_<start time>.txt` next to the exe, straight to disk, so a crash or power cut loses nothing. Each line carries a timestamp and the novel number. Failed chapters and images are also collected in `logs\failed.txt`. Passwords and the login key are never written to the log.

### Novels the site refuses

In a queue run, a novel is skipped (logged as `skipped` and in `logs\failed.txt`) and the queue goes on when not one chapter ever worked and the site keeps refusing: after 3 tries if it shows the adult/identity pop-up, after 10 tries for any other pop-up page. The pop-up text and its raw HTML are written to the log. Single downloads still retry forever. Set `QueueGiveUpAttempts` (or `IdentityGiveUpAttempts`) to 0 or a bigger number in `MainWin.cs` to change this.

### 19+ novels (adult mode)

Adult mode is a switch on your Novelpia account page, and a fresh login starts with it off. At the start of every novel the downloader sends the same request as that switch (`/proc/member_adt_mode`, `option=on`) and logs the answer: `OK` means it is on, `auth` means the site says the account is not identity-verified, `login` means the session is not logged in. It also keeps every cookie the site sets at login (the site issues its own `LOGINKEY`) and sends them back, like a browser does. You need an email and password filled in (the saved-key login cannot switch adult mode on). The account itself must be adult-verified on the site.

### Newer numbering checkbox

By default chapter files are numbered like the old downloader (chapter0000 is the first chapter in the novel's list, BONUS included, and From/To are chapter positions). Tick **Newer numbering** to use the newer upstream way instead: files are numbered by EP number, BONUS chapters are named `bonus_NNNN`, and From/To are EP numbers. The setting is remembered and is stored per queued novel when you add it to the list.

### cookie.txt (optional, full browser cookies)

By default the cookies the site sets when the app logs in are sent. Normally you do not need this file. If you want to send your own browser session instead, create a file called `cookie.txt` next to the exe and paste your browser's whole `Cookie` request header into it (DevTools, Network tab, any novelpia.com request, Request Headers, Cookie). When the file exists and is not empty it is sent instead of `LOGINKEY` alone, and the log shows the cookie names (never the values) at the start of each novel. Delete the file to go back. It holds your login, so never commit, zip or share it.

### useragent.txt (optional)

Create `useragent.txt` next to the exe with your browser's User-Agent line (in the browser Console on a normal page: `navigator.userAgent`). When present, it is used for the page and chapter requests instead of the built-in Android one. Use it together with `cookie.txt` so the requests look like they come from the browser the cookies belong to. Delete the file to go back.
