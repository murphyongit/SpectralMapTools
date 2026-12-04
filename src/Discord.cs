using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SpectralMapTools
{
    // Posts new personal bests to the speedrun Discord's #pbs channel.
    // The runner gets a link key from the bot (/link). The key holds the channel's webhook, their Discord user ID and a
    // secret. The secret never leaves the PC: the post carries an HMAC signature of the run record, which the bot checks
    // before it replaces the post with a proper PB card. So nobody can post PBs in someone else's name.
    public partial class Plugin
    {
        Opt optDiscordKey, optDiscordPost;
        public string discordStatus = "";
        string dkWebhook, dkUser, dkSecret;

        void InitDiscord()
        {
            optDiscordKey = Cfg.Bind("DiscordLinkKey", "");
            optDiscordPost = Cfg.Bind("DiscordPostPbs", "true");
            ParseDiscordKey(optDiscordKey.Value);
        }

        public bool DiscordLinked { get { return dkWebhook != null; } }
        public bool DiscordPostPbs { get { return optDiscordPost.Value != "false"; } set { optDiscordPost.Value = value ? "true" : "false"; Cfg.Save(); } }
        public string DiscordUserId { get { return dkUser; } }

        public bool SetDiscordKey(string key)
        {
            key = (key ?? "").Trim();
            if (!ParseDiscordKey(key)) { discordStatus = "That isn't a link key. In the Discord server type /link and copy the whole key."; return false; }
            optDiscordKey.Value = key; Cfg.Save(); discordStatus = "Linked."; return true;
        }

        public void UnlinkDiscord() { optDiscordKey.Value = ""; Cfg.Save(); dkWebhook = dkUser = dkSecret = null; discordStatus = "Unlinked."; }

        bool ParseDiscordKey(string key)
        {
            dkWebhook = dkUser = dkSecret = null;
            try
            {
                if (string.IsNullOrEmpty(key) || !key.StartsWith("SMT1.")) return false;
                string b = key.Substring(5).Replace('-', '+').Replace('_', '/');
                while (b.Length % 4 != 0) b += "=";
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(b)).Split('|');
                if (parts.Length != 4 || !parts[0].StartsWith("https://")) return false;
                dkWebhook = parts[0] + "/" + parts[1]; dkUser = parts[2]; dkSecret = parts[3];
                return true;
            }
            catch { dkWebhook = dkUser = dkSecret = null; return false; }
        }

        // called when a finished speedrun-mode run is a new personal best
        void PostPbToDiscord(float time, float oldPb)
        {
            if (!DiscordLinked || !DiscordPostPbs || string.IsNullOrEmpty(runSummaryPath) || !File.Exists(runSummaryPath)) return;
            string record;
            try { record = File.ReadAllText(runSummaryPath); } catch { return; }
            string fileName = Path.GetFileName(runSummaryPath), hook = dkWebhook, user = dkUser, secret = dkSecret;
            string summary = "New " + CategoryName + " PB: " + Fmt(time) + (oldPb > 0 ? " (−" + Fmt(oldPb - time) + ")" : "") + " · waiting for the bot to check it";
            discordStatus = "Posting your PB to Discord…";
            new Thread(() => SendPb(hook, user, secret, record, fileName, summary, oldPb)) { IsBackground = true }.Start();
        }

        void SendPb(string hook, string user, string secret, string record, string fileName, string summary, float oldPb)
        {
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                string sig;
                using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                    sig = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(record))).Replace("-", "").ToLowerInvariant();
                string oldPbS = oldPb > 0 ? oldPb.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "";
                // the footer carries what the bot needs; the rest is readable even if the bot is offline
                string payload = "{\"username\":\"PB tracker\",\"embeds\":[{\"title\":" + Json(summary) + ",\"color\":15913550,\"footer\":{\"text\":"
                    + Json("smt-pb|" + user + "|" + sig + "|" + oldPbS) + "}}],\"allowed_mentions\":{\"parse\":[]}}";
                string boundary = "----smt" + DateTime.Now.Ticks.ToString("x");
                var body = new MemoryStream();
                Action<string> w = s => { var b = Encoding.UTF8.GetBytes(s); body.Write(b, 0, b.Length); };
                w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"payload_json\"\r\nContent-Type: application/json\r\n\r\n" + payload + "\r\n");
                w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"files[0]\"; filename=\"" + fileName + "\"\r\nContent-Type: text/plain\r\n\r\n");
                var rb = Encoding.UTF8.GetBytes(record); body.Write(rb, 0, rb.Length);
                w("\r\n--" + boundary + "--\r\n");
                var req = (HttpWebRequest)WebRequest.Create(hook + "?wait=true");
                req.Method = "POST"; req.ContentType = "multipart/form-data; boundary=" + boundary; req.UserAgent = "SpectralMapTools/" + ModVersion; req.Timeout = 20000;
                var bytes = body.ToArray(); req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) { }
                discordStatus = "PB posted to Discord.";
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                discordStatus = r != null && (int)r.StatusCode == 404 ? "The link key no longer works (the channel was changed). Type /link in Discord for a new one." : "Couldn't post to Discord: " + e.Message;
                Bootstrap.Log("discord: " + e);
            }
            catch (Exception e) { discordStatus = "Couldn't post to Discord: " + e.Message; Bootstrap.Log("discord: " + e); }
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }

    public partial class Ui
    {
        void DiscordSection()
        {
            Section("DISCORD");
            if (p.DiscordLinked)
            {
                Hint("Linked to the Spectral Map Speedrunning Discord. New personal bests from speedrun mode are posted in #pbs with your time and stats.");
                p.DiscordPostPbs = Switch(p.DiscordPostPbs, "Post my new personal bests in #pbs");
                GUILayout.BeginHorizontal();
                if (Button("Unlink")) p.UnlinkDiscord();
                GUILayout.EndHorizontal();
            }
            else
            {
                Hint("Link the mod to your Discord account so your new personal bests show up in the server's #pbs channel automatically. In the server type /link, select the whole key it shows you and copy it (Ctrl+C), then press the button below.");
                GUILayout.BeginHorizontal();
                if (Button("Paste link key", true)) p.SetDiscordKey(GUIUtility.systemCopyBuffer);
                GUILayout.EndHorizontal();
            }
            if (!string.IsNullOrEmpty(p.discordStatus)) Hint(p.discordStatus);
        }
    }
}
