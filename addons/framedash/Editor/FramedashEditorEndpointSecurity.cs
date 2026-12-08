#if TOOLS
#nullable disable

using System;

namespace Framedash.Editor.Logic
{
    public static class FramedashEditorEndpointSecurity
    {
        private readonly struct UrlOrigin
        {
            public UrlOrigin(string scheme, string host, string port)
            {
                Scheme = scheme;
                Host = host;
                Port = port;
            }

            public string Scheme { get; }
            public string Host { get; }
            public string Port { get; }
        }

        public static bool IsCrossOriginRedirect(string configuredUrl, string effectiveUrl)
        {
            if (string.IsNullOrEmpty(effectiveUrl))
            {
                return false;
            }
            if (HasUnsafeUrlCharacter(configuredUrl) || HasUnsafeUrlCharacter(effectiveUrl))
            {
                return true;
            }

            // The runtime path fails open on an unparseable origin to avoid losing
            // collected telemetry (#1080). Editor reads are retriable with another
            // Fetch click, so there is no telemetry-loss cost to weigh against failing closed.
            if (!TryParseOrigin(configuredUrl, out UrlOrigin configuredOrigin)
                || !TryParseOrigin(effectiveUrl, out UrlOrigin effectiveOrigin))
            {
                return true;
            }
            return configuredOrigin.Scheme != effectiveOrigin.Scheme
                || configuredOrigin.Host != effectiveOrigin.Host
                || configuredOrigin.Port != effectiveOrigin.Port;
        }

        public static bool IsSameOrigin(string firstUrl, string secondUrl)
        {
            if (HasUnsafeUrlCharacter(firstUrl) || HasUnsafeUrlCharacter(secondUrl))
            {
                return false;
            }
            if (!TryParseOrigin(firstUrl, out UrlOrigin first)
                || !TryParseOrigin(secondUrl, out UrlOrigin second))
            {
                return false;
            }
            return first.Scheme == second.Scheme
                && first.Host == second.Host
                && first.Port == second.Port;
        }

        private static bool HasUnsafeUrlCharacter(string url)
        {
            if (url == null)
            {
                return true;
            }
            for (int i = 0; i < url.Length; i++)
            {
                char character = url[i];
                if (character < ' ' || character == (char)0x7f)
                {
                    return true;
                }
            }
            return url.IndexOf('@') >= 0 || url.IndexOf('\\') >= 0;
        }

        private static bool TryParseOrigin(string url, out UrlOrigin origin)
        {
            origin = new UrlOrigin();
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            int schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd <= 0)
            {
                return false;
            }
            string scheme = ToLowerAscii(url.Substring(0, schemeEnd));
            if (scheme != "http" && scheme != "https")
            {
                return false;
            }

            string remainder = url.Substring(schemeEnd + 3);
            int authorityEnd = IndexOfAuthorityEnd(remainder);
            string authority = authorityEnd < 0 ? remainder : remainder.Substring(0, authorityEnd);
            if (authority.Length == 0)
            {
                return false;
            }

            string host;
            string port = null;
            if (authority[0] == '[')
            {
                int close = authority.IndexOf(']');
                if (close < 0)
                {
                    return false;
                }
                host = authority.Substring(0, close + 1);
                string afterClose = authority.Substring(close + 1);
                if (afterClose.Length > 0)
                {
                    if (afterClose[0] != ':')
                    {
                        return false;
                    }
                    port = afterClose.Substring(1);
                }
            }
            else
            {
                int colon = authority.IndexOf(':');
                if (colon < 0)
                {
                    host = authority;
                }
                else
                {
                    host = authority.Substring(0, colon);
                    port = authority.Substring(colon + 1);
                }
            }
            if (host.Length == 0)
            {
                return false;
            }
            if (port == null)
            {
                port = scheme == "https" ? "443" : "80";
            }
            else if (!TryNormalizePort(port, out port))
            {
                return false;
            }
            origin = new UrlOrigin(scheme, ToLowerAscii(host), port);
            return true;
        }

        // Ports are compared as numbers ("0443" is 443), so the text is reduced to its canonical
        // decimal form. Anything that is not 1..65535 in ASCII digits fails the parse, which
        // every caller treats as a different origin.
        private static bool TryNormalizePort(string text, out string normalized)
        {
            normalized = string.Empty;
            if (text.Length == 0)
            {
                return false;
            }
            int value = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char character = text[i];
                if (character < '0' || character > '9')
                {
                    return false;
                }
                value = value * 10 + (character - '0');
                if (value > 65535)
                {
                    return false;
                }
            }
            if (value == 0)
            {
                return false;
            }
            normalized = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }

        private static int IndexOfAuthorityEnd(string value)
        {
            int result = -1;
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                if (character == '/' || character == '?' || character == '#')
                {
                    result = i;
                    break;
                }
            }
            return result;
        }

        private static string ToLowerAscii(string value)
        {
            char[] characters = value.ToCharArray();
            for (int i = 0; i < characters.Length; i++)
            {
                char character = characters[i];
                if (character >= 'A' && character <= 'Z')
                {
                    characters[i] = (char)(character - 'A' + 'a');
                }
            }
            return new string(characters);
        }
    }
}
#endif
