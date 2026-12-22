using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace JsonSchemaValidator;

/// <summary>
/// A URI reference split into the five components of RFC 3986 section 3: scheme, authority, path, query and fragment.
/// A component that is not there is <see langword="null"/>. The path is always there and may be empty.
/// Schema identifiers use this type and not <see cref="Uri"/>, because <see cref="Uri"/> refuses some URIs
/// that RFC 3986 allows and changes the text of others.
/// </summary>
internal readonly record struct UriReference(string? Scheme, string? Authority, string Path, string? Query, string? Fragment)
{
    // The regular expression of RFC 3986 Appendix B. It splits any string into the five components.
    private static readonly Regex ComponentPattern = new(
        @"^(([^:/?#]+):)?(//([^/?#]*))?([^?#]*)(\?([^#]*))?(#(.*))?$",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    // The port each scheme uses when its URI has none. RFC 3986 section 3.2.3 says a normaliser should leave out a port that has
    // this value. These are the schemes whose default port .NET's Uri also leaves out of Uri.AbsoluteUri, so a URI a program gives
    // as a Uri and the same URI written in a schema normalise to the same text.
    private static readonly Dictionary<string, int> DefaultPorts = new(StringComparer.Ordinal)
    {
        ["http"] = 80,
        ["https"] = 443,
        ["ws"] = 80,
        ["wss"] = 443,
        ["ftp"] = 21,
    };

    /// <summary>True when the reference has a scheme, as an absolute URI does.</summary>
    public bool HasScheme => Scheme is not null;

    /// <summary>Splits text into the five components, by RFC 3986 Appendix B. Every string splits.</summary>
    public static UriReference Parse(string text)
    {
        Match match = ComponentPattern.Match(text);
        return new UriReference(
            match.Groups[1].Success ? match.Groups[2].Value : null,
            match.Groups[3].Success ? match.Groups[4].Value : null,
            match.Groups[5].Value,
            match.Groups[6].Success ? match.Groups[7].Value : null,
            match.Groups[8].Success ? match.Groups[9].Value : null);
    }

    /// <summary>
    /// Reads a URI a program gave as a .NET <see cref="Uri"/>. It uses <see cref="Uri.AbsoluteUri"/>, which is a URI in the syntax of
    /// RFC 3986 also when the program made the <see cref="Uri"/> from a Windows file path, and then normalises it with <see cref="Normalize"/>.
    /// </summary>
    public static UriReference FromAbsoluteUri(Uri uri)
    {
        return Parse(uri.AbsoluteUri).Normalize();
    }

    /// <summary>True when the text is a URI-reference by the grammar of RFC 3986 section 4.1. Sections 8.2.1 and 8.2.3 of the Core standard.</summary>
    public static bool IsUriReference(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: false, international: false);
    }

    /// <summary>True when the text is a URI with a scheme by the grammar of RFC 3986 section 3. Sections 8.1.1 and 8.1.2 of the Core standard.</summary>
    public static bool IsUri(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: true, international: false);
    }

    /// <summary>
    /// Resolves a reference against this URI as its base, by the algorithm of RFC 3986 section 5.2.2, and normalises the result.
    /// This URI must have a scheme.
    /// </summary>
    public UriReference Resolve(UriReference reference)
    {
        string? scheme;
        string? authority;
        string path;
        string? query;

        if (reference.Scheme is not null)
        {
            scheme = reference.Scheme;
            authority = reference.Authority;
            path = RemoveDotSegments(reference.Path);
            query = reference.Query;
        }
        else
        {
            if (reference.Authority is not null)
            {
                authority = reference.Authority;
                path = RemoveDotSegments(reference.Path);
                query = reference.Query;
            }
            else
            {
                if (reference.Path.Length == 0)
                {
                    path = Path;
                    query = reference.Query ?? Query;
                }
                else
                {
                    path = reference.Path.StartsWith('/') ? RemoveDotSegments(reference.Path) : RemoveDotSegments(Merge(reference.Path));
                    query = reference.Query;
                }

                authority = Authority;
            }

            scheme = Scheme;
        }

        return new UriReference(scheme, authority, path, query, reference.Fragment).Normalize();
    }

    /// <summary>The same URI with no fragment.</summary>
    public UriReference WithoutFragment()
    {
        return this with { Fragment = null };
    }

    /// <summary>
    /// The one normalisation every URI in the library goes through: retrieval URIs, <c>$id</c>, <c>$schema</c>, references,
    /// the check for a retrieval URI added twice, and the <c>schemaUri</c> argument of <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/> or <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement, OutputFormat)"/>.
    /// It applies RFC 3986 section 6.2.2 and these parts of section 6.2.3, in this order:
    /// percent-encoding with upper-case hexadecimal digits and with unreserved characters decoded (6.2.2.1 and 6.2.2.2);
    /// the scheme in lower case, and the host in lower case outside percent-encoding (6.2.2.1);
    /// an empty port, and a port equal to the default of the scheme, left out (3.2.3 and 6.2.3);
    /// dot segments removed from the path of a URI that has a scheme (6.2.2.3);
    /// an empty path after an authority made "/" (6.2.3).
    /// The fragment is left as it is. Decoding comes before dot segments are removed, so "%2E" can never make a dot segment
    /// that a second normalisation would remove. Normalising the result again gives the same text.
    /// </summary>
    public UriReference Normalize()
    {
        string? scheme = Scheme?.ToLowerInvariant();
        string? authority = Authority is null ? null : NormalizeAuthority(scheme, Authority);
        string path = NormalizePercentEncoding(Path);
        if (scheme is not null)
        {
            path = RemoveDotSegments(path);
        }

        if (authority is not null && path.Length == 0)
        {
            path = "/";
        }
        else if (authority is null && path.StartsWith("//", StringComparison.Ordinal))
        {
            // Without an authority, a path that starts with "//" would be read as an authority the next time the text is parsed.
            // RFC 3986 section 3.3 forbids that path. "/." in front keeps the same path when it is resolved and read again.
            path = "/." + path;
        }

        return new UriReference(scheme, authority, path, Query is null ? null : NormalizePercentEncoding(Query), Fragment);
    }

    /// <summary>Puts the components back together, by RFC 3986 section 5.3.</summary>
    public override string ToString()
    {
        StringBuilder builder = new();
        if (Scheme is not null)
        {
            builder.Append(Scheme).Append(':');
        }

        if (Authority is not null)
        {
            builder.Append("//").Append(Authority);
        }

        builder.Append(Path);
        if (Query is not null)
        {
            builder.Append('?').Append(Query);
        }

        if (Fragment is not null)
        {
            builder.Append('#').Append(Fragment);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Decodes percent-encoding, as RFC 3986 section 2.1 defines it, from the bytes of UTF-8.
    /// A "%" that is not followed by two hexadecimal digits stays as it is.
    /// Returns <see langword="false"/> when the decoded bytes are not well-formed UTF-8, such as "%FF". Then the text names no
    /// character, and a fragment that holds it names no schema. RFC 3987 section 3.2 reads percent-encoding as UTF-8.
    /// </summary>
    public static bool TryPercentDecode(string text, out string decoded)
    {
        decoded = text;
        if (!text.Contains('%'))
        {
            return true;
        }

        List<byte> bytes = new(text.Length);
        StringBuilder builder = new(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '%' && IsHexDigit(text, index + 1) && IsHexDigit(text, index + 2))
            {
                bytes.Add(byte.Parse(text.AsSpan(index + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                index += 2;
                continue;
            }

            if (!TryFlushBytes(bytes, builder))
            {
                return false;
            }

            builder.Append(text[index]);
        }

        if (!TryFlushBytes(bytes, builder))
        {
            return false;
        }

        decoded = builder.ToString();
        return true;
    }

    /// <summary>
    /// Percent-encodes, as UTF-8, every character after the first "#" that RFC 3986 section 3.5 does not allow in a fragment. A "%"
    /// stays as it is, and so does the part before the "#". Text with half of a surrogate pair in the fragment comes back unchanged, because half
    /// a pair has no UTF-8 form. So the result is a URI-reference only when nothing else is wrong with the text.
    /// </summary>
    public static string PercentEncodeFragment(string text)
    {
        int hash = text.IndexOf('#', StringComparison.Ordinal);
        if (hash < 0 || JsonText.HasHalfSurrogatePair(text[(hash + 1)..]))
        {
            return text;
        }

        // JsonPointer.ToUriFragment encodes "%" too, so it gets the text between the "%" characters.
        return text[..(hash + 1)] + string.Join('%', text[(hash + 1)..].Split('%').Select(JsonPointer.ToUriFragment));
    }

    // RFC 3986 section 5.2.3.
    private string Merge(string referencePath)
    {
        if (Authority is not null && Path.Length == 0)
        {
            return "/" + referencePath;
        }

        int lastSlash = Path.LastIndexOf('/');
        return lastSlash < 0 ? referencePath : Path[..(lastSlash + 1)] + referencePath;
    }

    /// <summary>
    /// The algorithm of RFC 3986 section 5.2.4. The input buffer is the rest of the path from <c>position</c>, so no step copies it,
    /// and each character goes to the output once and leaves it at most once. The time is linear in the length of the path.
    /// </summary>
    private static string RemoveDotSegments(string path)
    {
        if (!path.Contains('.'))
        {
            return path;
        }

        StringBuilder output = new(path.Length);
        int position = 0;
        while (position < path.Length)
        {
            ReadOnlySpan<char> input = path.AsSpan(position);
            if (input.StartsWith("../", StringComparison.Ordinal))
            {
                // Step 2A.
                position += 3;
            }
            else if (input.StartsWith("./", StringComparison.Ordinal))
            {
                position += 2;
            }
            else if (input.StartsWith("/./", StringComparison.Ordinal))
            {
                // Step 2B: "/./" becomes "/".
                position += 2;
            }
            else if (input.SequenceEqual("/."))
            {
                // Step 2B: "/." at the end becomes "/", which step 2E then moves to the output.
                output.Append('/');
                position = path.Length;
            }
            else if (input.StartsWith("/../", StringComparison.Ordinal))
            {
                // Step 2C: "/../" becomes "/", and the last segment of the output goes.
                position += 3;
                RemoveLastSegment(output);
            }
            else if (input.SequenceEqual("/.."))
            {
                RemoveLastSegment(output);
                output.Append('/');
                position = path.Length;
            }
            else if (input.SequenceEqual(".") || input.SequenceEqual(".."))
            {
                // Step 2D.
                position = path.Length;
            }
            else
            {
                // Step 2E: move the first path segment, with its leading "/" if it has one, to the output.
                int end = input[(input[0] == '/' ? 1 : 0)..].IndexOf('/');
                int length = end < 0 ? input.Length : end + (input[0] == '/' ? 1 : 0);
                output.Append(input[..length]);
                position += length;
            }
        }

        return output.ToString();
    }

    private static void RemoveLastSegment(StringBuilder output)
    {
        int index = output.Length - 1;
        while (index >= 0 && output[index] != '/')
        {
            index--;
        }

        output.Length = Math.Max(index, 0);
    }

    // RFC 3986 section 3.2: authority = [ userinfo "@" ] host [ ":" port ]. Section 3.2.2 makes the host case-insensitive.
    private static string NormalizeAuthority(string? scheme, string authority)
    {
        string text = NormalizePercentEncoding(authority);
        int hostStart = text.LastIndexOf('@') + 1;
        int hostEnd = text.Length;
        int bracketEnd = text.LastIndexOf(']');
        int colon = text.LastIndexOf(':');
        if (colon >= hostStart && colon > bracketEnd)
        {
            hostEnd = colon;
        }

        string host = LowerCaseOutsidePercentEncoding(text[hostStart..hostEnd]);
        if (hostEnd == text.Length)
        {
            return text[..hostStart] + host;
        }

        // RFC 3986 section 3.2.2: a host that is not an IP literal in brackets holds no ":". When it does, the authority is not
        // well formed, and the port is left as it is, so that the next ":" is never read as a port the next time.
        string port = text[(hostEnd + 1)..];
        bool hostIsWellFormed = host.StartsWith('[')
            ? host.IndexOf(']') == host.Length - 1
            : host.IndexOfAny([':', '[', ']']) < 0;
        bool keepPort = !hostIsWellFormed || (port.Length > 0 && !IsDefaultPort(scheme, port));
        return text[..hostStart] + host + (keepPort ? ":" + port : string.Empty);
    }

    private static bool IsDefaultPort(string? scheme, string port)
    {
        return scheme is not null
            && DefaultPorts.TryGetValue(scheme, out int defaultPort)
            && port.All(char.IsAsciiDigit)
            && port.TrimStart('0') == defaultPort.ToString(CultureInfo.InvariantCulture);
    }

    // RFC 3986 section 6.2.2.1: the hexadecimal digits of percent-encoding stay upper case when the host goes to lower case.
    private static string LowerCaseOutsidePercentEncoding(string host)
    {
        StringBuilder builder = new(host.Length);
        for (int index = 0; index < host.Length; index++)
        {
            if (host[index] == '%' && IsHexDigit(host, index + 1) && IsHexDigit(host, index + 2))
            {
                builder.Append(host, index, 3);
                index += 2;
                continue;
            }

            builder.Append(char.ToLowerInvariant(host[index]));
        }

        return builder.ToString();
    }

    // RFC 3986 sections 6.2.2.1 and 6.2.2.2: hexadecimal digits in upper case, and unreserved characters decoded.
    // A "%" that does not start percent-encoding is not allowed by RFC 3986 section 2.1. It is written as "%25", so that a character
    // decoded after it can never make a new percent-encoding with it, which a second normalisation would then change.
    private static string NormalizePercentEncoding(string text)
    {
        if (!text.Contains('%'))
        {
            return text;
        }

        StringBuilder builder = new(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '%' && !(IsHexDigit(text, index + 1) && IsHexDigit(text, index + 2)))
            {
                builder.Append("%25");
                continue;
            }

            if (text[index] == '%')
            {
                char decoded = (char)byte.Parse(text.AsSpan(index + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (char.IsAsciiLetterOrDigit(decoded) || decoded is '-' or '.' or '_' or '~')
                {
                    builder.Append(decoded);
                }
                else
                {
                    builder.Append('%').Append(char.ToUpperInvariant(text[index + 1])).Append(char.ToUpperInvariant(text[index + 2]));
                }

                index += 2;
                continue;
            }

            builder.Append(text[index]);
        }

        return builder.ToString();
    }

    private static bool IsHexDigit(string text, int index)
    {
        return index < text.Length && char.IsAsciiHexDigit(text[index]);
    }

    private static bool TryFlushBytes(List<byte> bytes, StringBuilder builder)
    {
        if (bytes.Count == 0)
        {
            return true;
        }

        byte[] source = bytes.ToArray();
        char[] characters = new char[source.Length];
        OperationStatus status = Utf8.ToUtf16(source, characters, out _, out int written, replaceInvalidSequences: false);
        bytes.Clear();
        if (status != OperationStatus.Done)
        {
            return false;
        }

        builder.Append(characters, 0, written);
        return true;
    }
}
