using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;

namespace NovelpiaDownloader
{
    public class Novelpia
    {
        public string loginkey;

        // What the site handed out when the app logged in. It is sent with every later request,
        // the way a browser would, instead of only the app's own made-up LOGINKEY.
        public static string SessionCookie;
        public static string SessionKey;
        public static string SessionNote;

        public Novelpia()
        {
            var random = new Random();
            var characters = "0123456789abcdef";
            var firstPart = new string(Enumerable.Range(0, 32).Select(_ => characters[random.Next(characters.Length)]).ToArray());
            var secondPart = new string(Enumerable.Range(0, 32).Select(_ => characters[random.Next(characters.Length)]).ToArray());
            loginkey = firstPart + "_" + secondPart;
        }

        public bool Login(string id, string pw)
        {
            var uri = new Uri("https://novelpia.com/");
            var jar = new CookieContainer();
            var request = (HttpWebRequest)WebRequest.Create("https://novelpia.com/proc/login");
            request.Method = "POST";
            request.UserAgent = "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/112.0.0.0 Mobile Safari/537.36";
            request.ContentType = "application/x-www-form-urlencoded; charset=UTF-8";
            request.CookieContainer = jar;
            request.Headers.Add("cookie", $"LOGINKEY={loginkey};");
            using (var streamWriter = new StreamWriter(request.GetRequestStream()))
            {
                streamWriter.Write($"redirectrurl=&email={id}&wd={pw}");
            }
            var response = (HttpWebResponse)request.GetResponse();
            bool ok;
            using (var streamReader = new StreamReader(response.GetResponseStream()))
            {
                ok = streamReader.ReadToEnd().Contains("감사합니다");
            }
            if (!ok)
                return false;

            // Keep every cookie the site set at login. If it issued its own LOGINKEY, use that one.
            string serverKey = null;
            var names = new List<string>();
            var parts = new List<string>();
            foreach (Cookie c in jar.GetCookies(uri))
            {
                names.Add(c.Name);
                if (c.Name == "LOGINKEY") { serverKey = c.Value; continue; }
                parts.Add(c.Name + "=" + c.Value);
            }
            bool replaced = !string.IsNullOrEmpty(serverKey) && serverKey != loginkey;
            if (replaced)
                loginkey = serverKey;
            parts.Insert(0, "LOGINKEY=" + loginkey);
            SessionCookie = string.Join("; ", parts) + ";";
            SessionKey = loginkey;
            SessionNote = "the site set " + names.Count + " cookies at login"
                + (names.Count > 0 ? " (" + string.Join(", ", names) + ")" : "")
                + "; LOGINKEY " + (replaced ? "issued by the site and used instead of the app's own"
                    : serverKey == null ? "not set by the site, the app's own key is used" : "same as the app's own");
            return true;
        }
    }
}
