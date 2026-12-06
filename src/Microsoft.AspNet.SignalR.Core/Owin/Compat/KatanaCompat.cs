// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

#if NETCOREAPP
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

// Katana (Microsoft.Owin) only ships for .NET Framework. The SignalR core only ever used a tiny slice of it
// to read and write the raw OWIN environment dictionary. This file re-implements exactly that slice, with the
// same parsing rules as Katana 4.x, so the shared request/response code behaves identically on .NET 10.
namespace Microsoft.AspNet.SignalR.Owin.Compat
{
    internal interface IReadableStringCollection : IEnumerable<KeyValuePair<string, string[]>>
    {
        string this[string key] { get; }

        string Get(string key);

        IList<string> GetValues(string key);
    }

    internal interface IFormCollection : IReadableStringCollection
    {
    }

    internal interface IOwinContext
    {
        IDictionary<string, object> Environment { get; }

        OwinRequest Request { get; }

        OwinResponse Response { get; }
    }

    internal sealed class OwinContext : IOwinContext
    {
        public OwinContext(IDictionary<string, object> environment)
        {
            Environment = environment ?? throw new ArgumentNullException(nameof(environment));
            Request = new OwinRequest(environment);
            Response = new OwinResponse(environment);
        }

        public IDictionary<string, object> Environment { get; }

        public OwinRequest Request { get; }

        public OwinResponse Response { get; }
    }

    internal readonly struct PathString
    {
        public PathString(string value)
        {
            Value = value;
        }

        public string Value { get; }

        public bool HasValue => !String.IsNullOrEmpty(Value);

        public static PathString operator +(PathString left, PathString right) => new PathString(left.Value + right.Value);

        // Same escaping Katana's PathString.ToUriComponent uses (each segment is data-escaped).
        public string ToUriComponent() => HasValue ? String.Join("/", Value.Split('/').Select(Uri.EscapeDataString)) : String.Empty;

        public override string ToString() => Value ?? String.Empty;
    }

    internal class ReadableStringCollection : IReadableStringCollection
    {
        private readonly IDictionary<string, string[]> _store;

        public ReadableStringCollection(IDictionary<string, string[]> store)
        {
            _store = store ?? new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        }

        public string this[string key] => Get(key);

        public string Get(string key)
        {
            // Katana joins multiple values with a comma
            return _store.TryGetValue(key, out var values) && values != null ? String.Join(",", values) : null;
        }

        public IList<string> GetValues(string key)
        {
            return _store.TryGetValue(key, out var values) ? values : null;
        }

        public IEnumerator<KeyValuePair<string, string[]>> GetEnumerator() => _store.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class FormCollection : ReadableStringCollection, IFormCollection
    {
        public FormCollection(IDictionary<string, string[]> store)
            : base(store)
        {
        }
    }

    internal sealed class HeaderDictionary
    {
        private readonly IDictionary<string, string[]> _headers;

        public HeaderDictionary(IDictionary<string, string[]> headers)
        {
            _headers = headers;
        }

        public void Set(string key, string value)
        {
            if (_headers == null)
            {
                return;
            }

            if (String.IsNullOrEmpty(value))
            {
                _headers.Remove(key);
            }
            else
            {
                _headers[key] = new[] { value };
            }
        }

        public string Get(string key) => _headers != null && _headers.TryGetValue(key, out var values) && values != null ? String.Join(",", values) : null;
    }

    internal sealed class OwinRequest
    {
        private const string FormCacheKey = "Microsoft.Owin.Form#collection";
        private const string QueryCacheKey = "Microsoft.Owin.Query#dictionary";
        private const string QueryTextCacheKey = "Microsoft.Owin.Query#text";
        private const string CookiesCacheKey = "Microsoft.Owin.Cookies#dictionary";
        private const string CookiesTextCacheKey = "Microsoft.Owin.Cookies#text";

        private static readonly char[] _ampersandAndSemicolon = new[] { '&', ';' };
        private static readonly char[] _ampersand = new[] { '&' };
        private static readonly char[] _semicolonAndComma = new[] { ';', ',' };

        public OwinRequest(IDictionary<string, object> environment)
        {
            Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        }

        public IDictionary<string, object> Environment { get; }

        public string Scheme => Get<string>(OwinConstants.RequestScheme);

        public string Method => Get<string>(OwinConstants.RequestMethod);

        public PathString PathBase => new PathString(Get<string>(OwinConstants.RequestPathBase));

        public PathString Path => new PathString(Get<string>(OwinConstants.RequestPath));

        public string QueryString => Get<string>(OwinConstants.RequestQueryString);

        public Stream Body => Get<Stream>(OwinConstants.RequestBody);

        public IDictionary<string, string[]> RawHeaders => Get<IDictionary<string, string[]>>(OwinConstants.RequestHeaders);

        public IReadableStringCollection Headers => new ReadableStringCollection(RawHeaders);

        public string Host
        {
            get
            {
                var host = new ReadableStringCollection(RawHeaders).Get("Host");
                if (!String.IsNullOrWhiteSpace(host))
                {
                    return host;
                }

                // Same fallback as Katana's OwinHelpers.GetHost
                var localIpAddress = Get<string>(OwinConstants.LocalIpAddress) ?? "localhost";
                var localPort = Get<string>(OwinConstants.LocalPort);
                return String.IsNullOrWhiteSpace(localPort) ? localIpAddress : localIpAddress + ":" + localPort;
            }
        }

        public Uri Uri
        {
            get
            {
                var queryString = QueryString;
                return new Uri(Scheme + Uri.SchemeDelimiter + Host + (PathBase + Path).ToUriComponent() +
                               (String.IsNullOrEmpty(queryString) ? String.Empty : "?" + queryString));
            }
        }

        public IPrincipal User => Get<IPrincipal>(OwinConstants.User) ?? Get<IPrincipal>("owin.RequestUser");

        public IReadableStringCollection Query
        {
            get
            {
                var text = QueryString;
                if (Get<string>(QueryTextCacheKey) != text || !(Get<object>(QueryCacheKey) is IDictionary<string, string[]> query))
                {
                    query = ParseDelimited(text, _ampersandAndSemicolon);
                    Environment[QueryTextCacheKey] = text;
                    Environment[QueryCacheKey] = query;
                }

                return new ReadableStringCollection(query);
            }
        }

        public IEnumerable<KeyValuePair<string, string>> Cookies
        {
            get
            {
                var text = new ReadableStringCollection(RawHeaders).Get("Cookie");
                if (Get<string>(CookiesTextCacheKey) != text || !(Get<object>(CookiesCacheKey) is IDictionary<string, string> cookies))
                {
                    cookies = ParseCookies(text);
                    Environment[CookiesTextCacheKey] = text;
                    Environment[CookiesCacheKey] = cookies;
                }

                return cookies;
            }
        }

        public async Task<IFormCollection> ReadFormAsync()
        {
            if (Get<object>(FormCacheKey) is IFormCollection cached)
            {
                return cached;
            }

            string text;
            var body = Body ?? Stream.Null;

            // Same reader settings as Katana. Reads asynchronously because ASP.NET Core disallows synchronous IO.
            using (var reader = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4 * 1024, leaveOpen: true))
            {
                text = await reader.ReadToEndAsync().ConfigureAwait(false);
            }

            if (body.CanSeek)
            {
                body.Seek(0, SeekOrigin.Begin);
            }

            var form = new FormCollection(ParseDelimited(text, _ampersand));
            Environment[FormCacheKey] = form;
            return form;
        }

        public T Get<T>(string key) => Environment.TryGetValue(key, out var value) && value is T typed ? typed : default(T);

        internal static IDictionary<string, string[]> ParseDelimited(string text, char[] delimiters)
        {
            return ParsePairs(text, delimiters)
                .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Select(pair => pair.Value).ToArray(), StringComparer.OrdinalIgnoreCase);
        }

        // Katana's cookie collection: same tokenizer, first occurrence of a name wins.
        private static IDictionary<string, string> ParseCookies(string text)
        {
            var cookies = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var pair in ParsePairs(text, _semicolonAndComma).Where(pair => !cookies.ContainsKey(pair.Key)))
            {
                cookies.Add(pair.Key, pair.Value);
            }

            return cookies;
        }

        // Port of Katana's OwinHelpers.ParseDelimited: segments without '=' are skipped, leading whitespace
        // is trimmed from names, and both names and values are url-decoded with '+' treated as a space.
        private static IEnumerable<KeyValuePair<string, string>> ParsePairs(string text, char[] delimiters)
        {
            if (String.IsNullOrEmpty(text))
            {
                yield break;
            }

            int textLength = text.Length;
            int equalIndex = text.IndexOf('=');
            if (equalIndex == -1)
            {
                equalIndex = textLength;
            }

            int scanIndex = 0;
            while (scanIndex < textLength)
            {
                int delimiterIndex = text.IndexOfAny(delimiters, scanIndex);
                if (delimiterIndex == -1)
                {
                    delimiterIndex = textLength;
                }

                if (equalIndex < delimiterIndex)
                {
                    while (scanIndex != equalIndex && Char.IsWhiteSpace(text[scanIndex]))
                    {
                        ++scanIndex;
                    }

                    string name = text.Substring(scanIndex, equalIndex - scanIndex);
                    string value = text.Substring(equalIndex + 1, delimiterIndex - equalIndex - 1);

                    yield return new KeyValuePair<string, string>(Decode(name), Decode(value));

                    equalIndex = text.IndexOf('=', delimiterIndex);
                    if (equalIndex == -1)
                    {
                        equalIndex = textLength;
                    }
                }

                scanIndex = delimiterIndex + 1;
            }
        }

        private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
    }

    internal sealed class OwinResponse
    {
        public OwinResponse(IDictionary<string, object> environment)
        {
            Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        }

        public IDictionary<string, object> Environment { get; }

        public int StatusCode
        {
            get => Get<int?>(OwinConstants.ResponseStatusCode) ?? 200;
            set => Environment[OwinConstants.ResponseStatusCode] = value;
        }

        public string ReasonPhrase
        {
            get => Get<string>(OwinConstants.ResponseReasonPhrase);
            set => Environment[OwinConstants.ResponseReasonPhrase] = value;
        }

        public string ContentType
        {
            get => Headers.Get("Content-Type");
            set => Headers.Set("Content-Type", value);
        }

        public HeaderDictionary Headers => new HeaderDictionary(Get<IDictionary<string, string[]>>(OwinConstants.ResponseHeaders));

        public Stream Body => Get<Stream>(OwinConstants.ResponseBody);

        public T Get<T>(string key) => Environment.TryGetValue(key, out var value) && value is T typed ? typed : default(T);
    }
}
#endif
