using System;

internal static class WebPageAddress
{
    internal static bool TryBrowse(string input, out Uri address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 1800) return false;
        input = input.Trim();
        if (!input.Contains("://")) input = "https://" + input;
        return Uri.TryCreate(input, UriKind.Absolute, out address) && IsWeb(address);
    }

    internal static bool IsWeb(Uri address)
    {
        return address != null && (address.Scheme == "https" || address.Scheme == "http") &&
            !string.IsNullOrEmpty(address.Host) && address.UserInfo.Length == 0;
    }

    internal static bool TrySearchOrBrowse(string text, out Uri address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1800) return false;
        text = text.Trim();
        bool explicitlyAddress = text.Contains("://");
        Uri direct;
        if (TryBrowse(text, out direct) && (explicitlyAddress || direct.IsLoopback ||
            direct.HostNameType == UriHostNameType.IPv4 || direct.HostNameType == UriHostNameType.IPv6 ||
            direct.IdnHost.Contains(".")))
        {
            address = direct;
            return true;
        }
        if (explicitlyAddress || text.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        return Uri.TryCreate("https://duckduckgo.com/?q=" + Uri.EscapeDataString(text), UriKind.Absolute, out address);
    }

    internal static bool CanShareProgramme(Uri address)
    {
        if (!CanShare(address) || address.Fragment.Length != 0) return false;
        foreach (string segment in Uri.UnescapeDataString(address.AbsolutePath).ToLowerInvariant().Split('/'))
            if (segment == "login" || segment == "signin" || segment == "oauth" ||
                segment == "authorize" || segment == "callback" || segment == "account") return false;
        if (address.Query.Length == 0) return true;
        foreach (string pair in address.Query.Substring(1).Split('&'))
        {
            string key = Uri.UnescapeDataString(pair.Split('=')[0]).ToLowerInvariant();
            if ((address.Host == "youtube.com" || address.Host == "www.youtube.com" || address.Host == "youtu.be") &&
                (key == "v" || key == "list" || key == "index" || key == "t" || key == "si")) continue;
            if ((address.Host == "w2g.tv" || address.Host == "www.w2g.tv") && key == "r") continue;
            if (key == "v" || key == "t" || key == "start" || key == "autoplay") continue;
            return false;
        }
        return true;
    }

    internal static bool CanShare(Uri address)
    {
        if (!IsWeb(address) || address.Scheme != "https" || !address.IsDefaultPort ||
            address.AbsoluteUri.Length > 1800 || address.HostNameType != UriHostNameType.Dns) return false;
        string host = address.IdnHost.TrimEnd('.').ToLowerInvariant();
        return host.Contains(".") && !host.EndsWith(".localhost", StringComparison.Ordinal) &&
            !host.EndsWith(".local", StringComparison.Ordinal) && !host.EndsWith(".lan", StringComparison.Ordinal) &&
            !host.EndsWith(".internal", StringComparison.Ordinal) && !host.EndsWith(".home.arpa", StringComparison.Ordinal) &&
            host != "accounts.google.com";
    }
}

