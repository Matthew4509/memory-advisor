using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace MemoryAdvisor
{
    /// <summary>A place to search for a part. The search only opens in the browser; nothing is fetched by the app.</summary>
    public class Shop
    {
        public string Name = "", Domain = "", SearchPath = "";
        public string Button => "Search " + Name;
        public string UrlFor(string query) => "https://" + Domain + SearchPath + Uri.EscapeDataString(query ?? "");
    }

    /// <summary>Picks shop sites from the Windows region setting (read offline). Unknown regions get the US sites.</summary>
    public static class Shops
    {
        static readonly Dictionary<string, string> Ebay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "US", "www.ebay.com" }, { "GB", "www.ebay.co.uk" }, { "AU", "www.ebay.com.au" }, { "NZ", "www.ebay.com.au" },
            { "CA", "www.ebay.ca" }, { "IE", "www.ebay.ie" }, { "DE", "www.ebay.de" }, { "AT", "www.ebay.at" },
            { "CH", "www.ebay.ch" }, { "FR", "www.ebay.fr" }, { "IT", "www.ebay.it" }, { "ES", "www.ebay.es" },
            { "NL", "www.ebay.nl" }, { "PL", "www.ebay.pl" }, { "SG", "www.ebay.com.sg" }, { "MY", "www.ebay.com.my" },
            { "PH", "www.ebay.ph" }, { "HK", "www.ebay.com.hk" },
        };

        // PCPartPicker's country sites. Anywhere else uses the main (US) site.
        static readonly Dictionary<string, string> Pcpp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "AU", "au" }, { "BE", "be" }, { "CA", "ca" }, { "DE", "de" }, { "ES", "es" }, { "FR", "fr" },
            { "IN", "in" }, { "IE", "ie" }, { "IT", "it" }, { "NZ", "nz" }, { "GB", "uk" }, { "SE", "se" },
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetUserDefaultGeoName(StringBuilder geoName, int size);

        /// <summary>
        /// Windows' "Country or region" setting (Settings > Time & language > Language & region). That's the one people set
        /// to their country; number formats are often left as United States. Falls back to the formats on old Windows 10.
        /// </summary>
        public static string Region
        {
            get
            {
                try
                {
                    var sb = new StringBuilder(16);
                    if (GetUserDefaultGeoName(sb, sb.Capacity) > 0)
                    {
                        var g = sb.ToString().Trim();
                        if (g.Length == 2 && char.IsLetter(g[0]) && char.IsLetter(g[1])) return g.ToUpperInvariant();
                    }
                }
                catch { }   // missing before Windows 10 1709
                try { var r = RegionInfo.CurrentRegion.TwoLetterISORegionName; return string.IsNullOrEmpty(r) ? "US" : r.ToUpperInvariant(); }
                catch { return "US"; }
            }
        }

        /// <summary>"a, b or c"</summary>
        public static string Names()
        {
            var n = Current.ConvertAll(s => s.Name);
            return n.Count <= 1 ? string.Join("", n) : string.Join(", ", n.GetRange(0, n.Count - 1)) + " or " + n[n.Count - 1];
        }

        public static List<Shop> ForRegion(string region)
        {
            region = (region ?? "US").ToUpperInvariant();
            var list = new List<Shop>();
            var ebay = Ebay.TryGetValue(region, out var e) ? e : Ebay["US"];
            list.Add(new Shop { Name = ebay.Substring(4), Domain = ebay, SearchPath = "/sch/i.html?_nkw=" });
            if (region == "AU") list.Add(new Shop { Name = "StaticICE", Domain = "www.staticice.com.au", SearchPath = "/cgi-bin/search.cgi?q=" });
            if (region == "NZ") list.Add(new Shop { Name = "StaticICE", Domain = "www.staticice.co.nz", SearchPath = "/cgi-bin/search.cgi?q=" });
            var pc = Pcpp.TryGetValue(region, out var sub) ? sub + ".pcpartpicker.com" : "pcpartpicker.com";
            list.Add(new Shop { Name = "PCPartPicker", Domain = pc, SearchPath = "/search/?q=" });
            return list;
        }

        static List<Shop> current;
        public static List<Shop> Current => current ?? (current = ForRegion(Region));
    }
}
