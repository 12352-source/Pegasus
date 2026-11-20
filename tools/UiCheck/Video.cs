using Microsoft.Playwright;

/// <summary>
/// Records a captioned "what you can do on this screen" video of one page, using the sample data only.
/// A drawn pointer moves to each thing being explained, a yellow box outlines it and a caption explains it.
/// Nothing is saved: edits are undone and the new-lender form is cancelled.
/// </summary>
/// Each page's script is a method named after its guide in PascalCase (lenders -> Lenders, payment-terms -> PaymentTerms):
/// Lenders is below; the others are in Videos/<Name>.cs. A script gets the Tour (pointer, outline, captions, voice) and the page,
/// starts on the Home page, and must leave the sample data as it found it so it can be recorded again.
static partial class Video
{
    // The overlay: caption bar, highlight box, pointer and title card. Added to every page the browser opens.
    const string Overlay = """
    (() => {
      if (window.__tour) return;
      const css = `
        #tour-cap { position: fixed; left: 50%; bottom: 28px; transform: translateX(-50%); max-width: 1000px; width: calc(100% - 120px);
          background: rgba(20,24,33,.92); color: #fff; font: 600 22px/1.4 "Segoe UI", system-ui, sans-serif; padding: 16px 24px;
          border-radius: 10px; box-shadow: 0 6px 24px rgba(0,0,0,.35); z-index: 2147483646; opacity: 0; transition: opacity .3s; text-align: center; }
        #tour-cap.on { opacity: 1; }
        #tour-cap.top { bottom: auto; top: 24px; }
        #tour-box { position: fixed; border: 4px solid #ffc400; border-radius: 8px; box-shadow: 0 0 0 9999px rgba(0,0,0,.18);
          z-index: 2147483644; pointer-events: none; opacity: 0; transition: opacity .3s, left .45s, top .45s, width .45s, height .45s; }
        #tour-box.on { opacity: 1; }
        #tour-ptr { position: fixed; left: 1240px; top: 760px; width: 28px; height: 28px; z-index: 2147483647; pointer-events: none;
          transition: left .8s ease-in-out, top .8s ease-in-out; }
        #tour-ptr.click::after { content: ""; position: absolute; left: -16px; top: -16px; width: 32px; height: 32px; border-radius: 50%;
          border: 3px solid #ffc400; animation: tour-ring .5s ease-out; }
        @keyframes tour-ring { from { transform: scale(.3); opacity: 1 } to { transform: scale(1.6); opacity: 0 } }
        #tour-card { position: fixed; inset: 0; background: #1b3a5c; color: #fff; display: flex; flex-direction: column; align-items: center;
          justify-content: center; z-index: 2147483647; font-family: "Segoe UI", system-ui, sans-serif; opacity: 0; transition: opacity .5s; pointer-events: none; }
        #tour-card.on { opacity: 1; }
        #tour-card h1 { font-size: 52px; margin: 0 0 12px; color: #fff; }
        #tour-card p { font-size: 26px; margin: 0; opacity: .85; max-width: 900px; padding: 0 40px; text-align: center; line-height: 1.4; }`;
      const add = (tag, id, html) => { const e = document.createElement(tag); e.id = id; if (html) e.innerHTML = html; document.documentElement.appendChild(e); return e; };
      const start = () => {
        add('style', 'tour-css').textContent = css;
        const cap = add('div', 'tour-cap'), box = add('div', 'tour-box'), card = add('div', 'tour-card', '<h1></h1><p></p>');
        const ptr = add('div', 'tour-ptr', '<svg viewBox="0 0 24 24" width="28" height="28"><path d="M3 2l7 19 2.6-7.6L20 11z" fill="#fff" stroke="#000" stroke-width="1.6" stroke-linejoin="round"/></svg>');
        // target: the outlined thing. aim: what the pointer rests on (the last thing outlined or clicked).
        let target = null, aim = null;
        const follow = () => {
          if (target && target.isConnected) {
            const r = target.getBoundingClientRect();
            Object.assign(box.style, { left: (r.left - 8) + 'px', top: (r.top - 8) + 'px', width: (r.width + 16) + 'px', height: (r.height + 16) + 'px' });
            // keep the caption off whatever is being explained
            cap.classList.toggle('top', r.bottom > innerHeight - 190 && r.top > 200);
          } else cap.classList.remove('top');
          if (aim && aim.isConnected) {
            const r = aim.getBoundingClientRect();
            ptr.style.left = (r.left + Math.min(r.width / 2, 60)) + 'px'; ptr.style.top = (r.top + Math.min(r.height / 2, 40)) + 'px';
          }
          requestAnimationFrame(follow);
        };
        follow();
        window.__tour = {
          say: t => { cap.textContent = t; cap.classList.toggle('on', !!t); },
          box: el => { target = el; box.classList.toggle('on', !!el); if (el) aim = el; },
          aim: el => { aim = el; },
          click: () => { ptr.classList.remove('click'); void ptr.offsetWidth; ptr.classList.add('click'); },
          card: (h, p) => { card.querySelector('h1').textContent = h || ''; card.querySelector('p').textContent = p || ''; card.classList.toggle('on', !!h); },
          // keep the pointer where it was when a link loads a new page
          restore: (x, y) => { ptr.style.transition = 'none'; ptr.style.left = x + 'px'; ptr.style.top = y + 'px'; void ptr.offsetWidth; ptr.style.transition = ''; },
        };
      };
      if (document.documentElement) start(); else document.addEventListener('DOMContentLoaded', start);
    })();
    """;

    /// <summary>Records the page's walk-through with narration and writes &lt;videoDir&gt;/&lt;which&gt;.mp4.</summary>
    public static async Task RunAsync(string baseUrl, string outDir, string videoDir, string which)
    {
        if (which == "all")
        {
            foreach (var slug in Sls.Application.Help.HelpLibrary.Catalog.Select(g => g.Slug).Where(s => Script(s) is not null))
                await RunAsync(baseUrl, outDir, videoDir, slug);
            return;
        }
        var script = Script(which) ?? throw new ArgumentException($"No video script for {which}. Add a method {Pascal(which)} in Videos/{Pascal(which)}.cs.");
        var ffmpeg = FindFfmpeg();
        // Playwright needs its own small ffmpeg to record; this downloads it once (a no-op afterwards).
        if (Microsoft.Playwright.Program.Main(["install", "ffmpeg"]) != 0) throw new InvalidOperationException("Couldn't install Playwright's ffmpeg.");

        var rawDir = Path.Combine(outDir, "video-raw");
        Directory.CreateDirectory(rawDir);
        var narrator = new Narrator(Path.Combine(outDir, "video-voice-" + which), Environment.GetEnvironmentVariable("SMOKE_VOICE") ?? "Zira");
        using var pw = await Playwright.CreateAsync();
        await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var size = new ViewportSize { Width = 1280, Height = 800 };
        var context = await browser.NewContextAsync(new() { ViewportSize = size, RecordVideoDir = rawDir, RecordVideoSize = new() { Width = 1280, Height = 800 } });
        await context.AddInitScriptAsync(Overlay);
        var page = await context.NewPageAsync();
        var clock = System.Diagnostics.Stopwatch.StartNew(); // recording starts with the page; voice clips are placed by this clock
        var tour = new Tour(page, narrator, clock);

        await page.GotoAsync(baseUrl);
        await page.Locator("h1").First.WaitForAsync(new() { Timeout = 30000 });
        await (Task)script.Invoke(null, [tour, page])!;

        var path = await page.Video!.PathAsync();
        await context.CloseAsync(); // the video file is finished when the browser context closes
        Directory.CreateDirectory(videoDir);
        var final = Path.Combine(videoDir, which + ".mp4");
        await MuxAsync(ffmpeg, path, narrator.Clips, tour.StartAt, final);
        Console.WriteLine($"video: {final} ({new FileInfo(final).Length / 1024 / 1024.0:0.0} MB, {narrator.Clips.Count} voice clips)");
    }

    /// <summary>
    /// The full ffmpeg (winget install Gyan.FFmpeg): FFMPEG, else %LOCALAPPDATA%\Programs\ffmpeg\bin (where it goes when
    /// winget can't finish the install), else PATH, else winget's package folder.
    /// </summary>
    static string FindFfmpeg()
    {
        if (Environment.GetEnvironmentVariable("FFMPEG") is { Length: > 0 } set) return set;
        var mine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ffmpeg", "bin", "ffmpeg.exe");
        if (File.Exists(mine)) return mine;
        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d.Trim(), "ffmpeg.exe")).FirstOrDefault(File.Exists);
        if (onPath is not null) return onPath;
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        return (Directory.Exists(winget) ? Directory.EnumerateFiles(winget, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault() : null)
            ?? throw new InvalidOperationException("ffmpeg not found. Install it with: winget install Gyan.FFmpeg");
    }

    /// <summary>Lays each voice clip onto the silent recording at its moment and saves a small MP4 (H.264 + AAC) that every browser plays.</summary>
    static async Task MuxAsync(string ffmpeg, string video, IReadOnlyList<(string Wav, TimeSpan At)> clips, TimeSpan cut, string output)
    {
        // cut: the page loading before the title card, so the first frame (the picture shown before Play) is the title card
        var start = new System.Diagnostics.ProcessStartInfo(ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-y", "-hide_banner", "-loglevel", "error", "-ss", cut.TotalSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture), "-i", video }) start.ArgumentList.Add(a);
        foreach (var c in clips) { start.ArgumentList.Add("-i"); start.ArgumentList.Add(c.Wav); }
        var chains = clips.Select((c, i) => $"[{i + 1}:a]aresample=48000,adelay={(long)Math.Max(0, (c.At - cut).TotalMilliseconds)}:all=1[v{i}]");
        var filter = string.Join(";", chains) + ";" + string.Concat(clips.Select((_, i) => $"[v{i}]")) + $"amix=inputs={clips.Count}:normalize=0:dropout_transition=0[voice]";
        foreach (var a in new[]
        {
            "-filter_complex", filter, "-map", "0:v", "-map", "[voice]",
            // screens are mostly still, so a high CRF stays sharp and small; faststart lets the browser play before it's all downloaded
            "-c:v", "libx264", "-preset", "slow", "-crf", "26", "-tune", "stillimage", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "96k", "-movflags", "+faststart", output,
        }) start.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(start)!;
        var errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed: " + errors);
    }

    /// <summary>Turns caption text into speech with a Windows voice (Zira, Mark or David), one WAV file per caption.</summary>
    sealed class Narrator
    {
        readonly string _dir;
        readonly Windows.Media.SpeechSynthesis.SpeechSynthesizer _synth = new();
        public List<(string Wav, TimeSpan At)> Clips { get; } = [];

        public Narrator(string dir, string voice)
        {
            _dir = dir;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.CreateDirectory(dir);
            _synth.Voice = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.DisplayName.Contains(voice, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No Windows voice called {voice}. Installed: {string.Join(", ", Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.Select(v => v.DisplayName))}");
        }

        /// <summary>Makes the clip now; <see cref="Placed"/> records when it starts in the video.</summary>
        public async Task<(string Wav, TimeSpan Length)> SpeakAsync(string text)
        {
            using var speech = await _synth.SynthesizeTextToStreamAsync(text);
            using var memory = new MemoryStream();
            await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(speech).CopyToAsync(memory);
            var wav = memory.ToArray();
            var path = Path.Combine(_dir, $"{Clips.Count + 1:000}.wav");
            await File.WriteAllBytesAsync(path, wav);
            return (path, WavLength(wav));
        }

        public void Placed(string wav, TimeSpan at) => Clips.Add((wav, at));

        /// <summary>A PCM WAV's length: the data chunk's size over the bytes per second in the header.</summary>
        static TimeSpan WavLength(byte[] wav)
        {
            var bytesPerSecond = BitConverter.ToInt32(wav, 28);
            for (var i = 12; i + 8 <= wav.Length; i += 8 + BitConverter.ToInt32(wav, i + 4))
                if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a')
                    return TimeSpan.FromSeconds(BitConverter.ToInt32(wav, i + 4) / (double)bytesPerSecond);
            throw new InvalidOperationException("Not a WAV file.");
        }
    }

    static string Pascal(string slug) => string.Concat(slug.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>The script for a guide, or null when it has none yet.</summary>
    static System.Reflection.MethodInfo? Script(string slug) =>
        typeof(Video).GetMethod(Pascal(slug), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, [typeof(Tour), typeof(IPage)]);

    static async Task Lenders(Tour t, IPage page)
    {
        await t.Card("The Lenders page", "What you can do on this screen");
        await t.Pause(1000);
        await t.Card(null);

        await t.Click(page.Locator("nav.sidebar a[href='lenders']"), "To get to the Lenders page, click Lenders in the menu on the left.");
        await page.Locator("h2:has-text('Find a lender')").WaitForAsync();
        await t.Pause(1200);
        await t.Say("The Lenders page holds each lender's name, address, phones and bank details, plus its settings for credit reporting, ACH files and bills.");
        await t.Say("Every loan program, and so every loan, belongs to one lender.");

        await t.Point(page.Locator("a.page-help"), "Stuck? \"How to use this page\" opens the written step-by-step guide for this screen.");

        var search = page.Locator("label:has-text('Code or name') input");
        await t.Point(search, "To find a lender, type part of its code or name here...");
        await search.ClickAsync();
        await t.Type(search, "demo");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }), "...and click Search.");
        await t.Pause(1000);
        await t.Point(page.Locator("table.grid thead").First, "Click the Code or Name heading to sort the list. Programs shows how many loan programs the lender has.");
        await t.Click(page.Locator("table.grid tbody button.link").First, "Click the lender's code to open it.");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Details" }).WaitForAsync();
        await t.Pause(1500);

        await t.Point(page.Locator("[role=tablist]").First, "A lender's settings are split across five tabs: Details, Metro 2, NACHA, Billing and History.");
        await t.Point(page.Locator("label:has-text('Lender code')").First, "The lender code can't be changed once the lender is added, because loan files refer to it.");
        await t.Point(page.Locator("h3:has-text('Address')"), "Details also holds the lender's address and phones. The borrower call center phone is the number printed on bills and letters.");
        await t.Point(page.Locator("fieldset:has(legend:has-text('ACH account number'))"), "For safety, only the last four digits of the ACH bank account show. Type a new number to replace it, or tick Remove it.");

        var phone = page.Locator("label:has-text('Staff contact phone') input").First;
        await t.Point(phone, "To change something, just type over it. Let's change the staff phone...");
        await t.Type(phone, "4025550199", replace: true);
        await t.Point(page.Locator("div.actions"), "Save keeps your changes. Undo changes throws away anything you haven't saved yet. Delete only works for a lender with no loan programs or loans.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Undo changes" }), "We'll click Undo changes, so nothing is saved.");
        await t.Pause(1200);

        await t.Tab("Metro 2", "The Metro 2 tab holds the credit bureau reporting settings. They're only required once one of the lender's loan programs reports to the bureaus.");
        await t.Tab("NACHA", "The NACHA tab holds the bank details used to build ACH debit files. Get these from the lender's bank.");
        await t.Tab("Billing", "The Billing tab sets where borrowers mail payments and which bill template to use.");
        await t.Say("A lender gets no bills until it has both a payment mailing address and a bill template.");
        await t.Tab("History", "History shows who changed what, and when.");

        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "New lender" }), "To add a lender, click New lender.");
        await t.Pause(1200);
        await t.Point(page.Locator("label:has-text('Lender code')").First, "Type the lender code and name, fill in what you have on each tab, then click Add lender.");
        await t.Click(page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }), "Cancel throws the new lender away. We'll cancel this one.");
        await t.Pause(1200);

        await t.Say(null);
        await t.Box(null);
        await t.Card("That's the Lenders page", "For step-by-step help, click \"How to use this page\"");
        await t.Pause(1500);
    }

    sealed class Tour(IPage page, Narrator voice, System.Diagnostics.Stopwatch clock)
    {
        double _x = 1240, _y = 760;
        /// <summary>When the first title card was fully showing: the finished video starts there.</summary>
        public TimeSpan StartAt { get; private set; }

        public Task Pause(int ms) => page.WaitForTimeoutAsync(ms);
        public Task Box(ILocator? el) => el is null ? page.EvaluateAsync("() => __tour.box(null)") : el.EvaluateAsync("e => __tour.box(e)");

        /// <summary>A full-screen title card; the voice reads it out.</summary>
        public async Task Card(string? title, string? sub = null)
        {
            var clip = title is null ? default : await voice.SpeakAsync(title + ". " + sub);
            await page.EvaluateAsync("([h, p]) => __tour.card(h, p)", new[] { title, sub });
            await Pause(600);
            if (StartAt == TimeSpan.Zero && title is not null) StartAt = clock.Elapsed;
            if (title is not null) await Speak(clip);
        }

        /// <summary>Shows a caption and reads it aloud; the caption stays until the voice is done, plus a beat.</summary>
        public async Task Say(string? text)
        {
            var clip = text is null ? default : await voice.SpeakAsync(text); // made before the caption shows, so the two start together
            await page.EvaluateAsync("t => __tour.say(t)", text);
            if (text is not null) await Speak(clip);
        }

        async Task Speak((string Wav, TimeSpan Length) clip)
        {
            voice.Placed(clip.Wav, clock.Elapsed);
            await Pause((int)clip.Length.TotalMilliseconds + 700);
        }

        /// <summary>The left menu is a tree (2026-11-19): a link in a closed group isn't visible, so the group is opened first, as a person would.</summary>
        async Task OpenMenuGroupAsync(ILocator el)
        {
            var group = el.Locator("xpath=ancestor::div[contains(@class,'nav-items')]");
            if (await group.CountAsync() > 0 && await group.First.GetAttributeAsync("hidden") is not null)
            {
                var toggle = el.Locator("xpath=ancestor::div[contains(@class,'nav-group')]/button");
                await MoveTo(toggle);
                await toggle.ClickAsync();
                await Pause(500);
            }
        }

        /// <summary>Scrolls the thing to the middle of the screen (when the page can scroll) and glides the pointer to it.</summary>
        async Task MoveTo(ILocator el)
        {
            await OpenMenuGroupAsync(el);
            await el.EvaluateAsync("e => e.scrollIntoView({ block: 'center', behavior: 'smooth' })");
            await Pause(500);
            await el.EvaluateAsync("e => __tour.aim(e)");
            var b = await el.BoundingBoxAsync() ?? throw new InvalidOperationException("Can't see " + el);
            (_x, _y) = (b.X + Math.Min(b.Width / 2, 60), b.Y + Math.Min(b.Height / 2, 40));
            await page.Mouse.MoveAsync((float)_x, (float)_y);
            await Pause(850);
        }

        public async Task Point(ILocator el, string text)
        {
            el = el.First;
            await MoveTo(el);
            await Box(el);
            await Say(text);
        }

        /// <summary>Types slowly, then leaves the box without moving to the next one (Blazor saves the value on change).</summary>
        public async Task Type(ILocator el, string value, bool replace = false)
        {
            if (replace) await el.SelectTextAsync();
            await el.PressSequentiallyAsync(value, new() { Delay = 110 });
            await el.EvaluateAsync("e => e.blur()");
            await Pause(600);
        }

        public async Task Click(ILocator el, string text)
        {
            await Point(el, text);
            await page.EvaluateAsync("() => __tour.click()");
            await Pause(400);
            await Box(null);
            await el.First.ClickAsync();
            // a menu link loads a new page, which starts with a fresh overlay: put the pointer back
            await page.WaitForFunctionAsync("() => !!window.__tour");
            await page.EvaluateAsync("([x, y]) => __tour.restore(x, y)", new[] { _x, _y });
        }

        public async Task Tab(string name, string text)
        {
            var tab = page.GetByRole(AriaRole.Tab, new() { Name = name });
            await Click(tab, $"Click the {name} tab.");
            await Pause(1500);
            await Box(page.Locator("section.panel.wide"));
            await tab.EvaluateAsync("e => __tour.aim(e)"); // the pointer stays on the tab
            await Say(text);
        }
    }
}
