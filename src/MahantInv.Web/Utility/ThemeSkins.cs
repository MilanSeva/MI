using Microsoft.AspNetCore.Http;
using System.Collections.Generic;
using System.Linq;

namespace MahantInv.Web.Utility
{
    /// <summary>
    /// One AdminLTE skin: the background of the header and the sidebar plus the colour used as Bootstrap's "primary".
    /// A region that isn't dark follows the page's light/dark mode.
    /// </summary>
    public record ThemeSkin(string Key, string Name, string Group, string HeaderClass, bool HeaderDark,
        string SidebarClass, bool SidebarDark, string Primary, string AccentA, string AccentB)
    {
        public string HeaderTheme => HeaderDark ? "dark" : null;
        public string SidebarTheme => SidebarDark ? "dark" : null;
        /// <summary>Value of data-lte-primary; null leaves Bootstrap's own blue.</summary>
        public string PrimaryAttribute => Primary == "primary" ? null : Primary;
    }

    /// <summary>
    /// The skin presets that ship with the free (MIT) AdminLTE 4.10 colour sheet, lib/adminlte/css/adminlte-colors.min.css.
    /// The choice is kept in a cookie so the server renders the right skin straight away; wwwroot/js/theme.js writes it.
    /// </summary>
    public static class ThemeSkins
    {
        public const string CookieName = "mi-skin";

        public static readonly IReadOnlyList<ThemeSkin> All =
        [
            new("default", "Default", "Semi-dark", "bg-body", false, "bg-body-secondary", true, "primary", "primary", "teal"),
            new("graphite", "Graphite", "Semi-dark", "bg-body", false, "text-bg-graphite", true, "indigo", "indigo", "amber"),
            new("navy", "Navy", "Semi-dark", "bg-body", false, "text-bg-navy", true, "teal", "teal", "pink"),
            new("steel", "Steel", "Semi-dark", "bg-body", false, "text-bg-steel", true, "sky", "sky", "orange"),
            new("midnight", "Midnight", "Semi-dark", "bg-body", false, "text-bg-midnight", true, "violet", "violet", "teal"),
            new("indigo", "Indigo", "Semi-dark", "bg-body", false, "text-bg-indigo", true, "indigo", "teal", "orange"),

            new("light", "Light", "Light", "bg-body", false, "bg-body", false, "primary", "primary", "teal"),
            new("light-indigo", "Light & indigo", "Light", "text-bg-indigo", true, "bg-body-tertiary", false, "indigo", "indigo", "pink"),
            new("light-sky", "Light & sky", "Light", "text-bg-sky", true, "bg-body", false, "sky", "sky", "amber"),

            new("navy-sky", "Navy & sky", "Full dark", "text-bg-sky", true, "text-bg-navy", true, "sky", "teal", "pink"),
            new("midnight-mono", "Midnight mono", "Full dark", "text-bg-midnight", true, "text-bg-midnight", true, "indigo", "indigo", "pink"),
            new("steel-mono", "Steel mono", "Full dark", "text-bg-steel", true, "text-bg-steel", true, "sky", "sky", "amber"),
            new("slate-teal", "Slate & teal", "Full dark", "text-bg-teal", true, "text-bg-slate", true, "teal", "indigo", "pink"),
            new("graphite-orange", "Graphite & orange", "Full dark", "text-bg-orange", true, "text-bg-graphite", true, "orange", "orange", "amber"),

            new("violet-mono", "Violet mono", "Coloured & gradient", "text-bg-violet", true, "text-bg-violet", true, "violet", "teal", "amber"),
            new("gradient-indigo", "Gradient indigo", "Coloured & gradient", "bg-body", false, "bg-gradient-indigo", true, "indigo", "indigo", "teal"),
            new("gradient-teal", "Gradient teal", "Coloured & gradient", "bg-body", false, "bg-gradient-teal", true, "teal", "teal", "amber"),
        ];

        /// <summary>The visitor's skin; an absent or unknown cookie value gives the default one.</summary>
        public static ThemeSkin Current(HttpRequest request)
        {
            var key = request.Cookies[CookieName];
            return All.FirstOrDefault(s => s.Key == key) ?? All[0];
        }
    }
}
