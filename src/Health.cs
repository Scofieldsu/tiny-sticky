using System;
using System.Collections.Generic;
using System.Net;

namespace TinySticky {
    internal static class Health {
        // A redirect (for example to a login page) still proves the service answers.
        internal static bool Probe(string url, int timeoutMs) {
            if (string.IsNullOrWhiteSpace(url)) return true;
            try {
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.Timeout = timeoutMs;
                request.ReadWriteTimeout = timeoutMs;
                request.Proxy = null;
                request.AllowAutoRedirect = false;
                using (var response = (HttpWebResponse)request.GetResponse())
                    return Answers((int)response.StatusCode);
            } catch (WebException ex) {
                var response = ex.Response as HttpWebResponse;
                if (response != null) {
                    int code = (int)response.StatusCode;
                    response.Close();
                    return Answers(code);
                }
                return false;
            } catch {
                return false;
            }
        }

        static bool Answers(int code) {
            return code >= 200 && code < 400;
        }
    }

    internal sealed class HealthMemory {
        readonly Dictionary<string, int> _failures = new Dictionary<string, int>();
        readonly int _needed;

        internal HealthMemory(int needed) {
            _needed = Math.Max(1, needed);
        }

        internal bool Failing(string key, bool ok) {
            lock (_failures) {
                int count;
                _failures.TryGetValue(key, out count);
                count = ok ? 0 : count + 1;
                _failures[key] = count;
                return count >= _needed;
            }
        }

        internal void Reset(string key) {
            lock (_failures) _failures.Remove(key);
        }
    }
}
