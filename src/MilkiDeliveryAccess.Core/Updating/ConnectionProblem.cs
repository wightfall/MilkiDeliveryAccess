using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace MilkiDeliveryAccess.Core.Updating
{
    /// <summary>
    /// Tells a missing or lost internet connection from other errors, so that the installer can say it in plain words.
    /// </summary>
    public static class ConnectionProblem
    {
        public static bool Is(Exception? error)
        {
            for (Exception? e = error; e != null; e = e.InnerException)
            {
                // A request that got an answer, such as HTTP 404, has no inner exception.
                if (e is SocketException || e is TaskCanceledException || (e is HttpRequestException && e.InnerException != null))
                {
                    return true;
                }

                // Thrown when the server closes the connection too early. Other IO errors, such as a full disk, are not.
                if (e is IOException && (e.Source == "System.Net.Http" || e.Source == "System.Net.Security"))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The error with its causes in the system's own words, for the log.</summary>
        public static string Describe(Exception error)
        {
            var messages = new List<string>();
            for (Exception? e = error; e != null; e = e.InnerException)
            {
                // .NET often repeats the inner message with an address behind it.
                string inner = e.Message.TrimEnd('.', ' ');
                if (!messages.Exists(m => m.IndexOf(inner, StringComparison.Ordinal) >= 0)) messages.Add(e.Message);
            }
            return string.Join(" ", messages);
        }
    }
}
