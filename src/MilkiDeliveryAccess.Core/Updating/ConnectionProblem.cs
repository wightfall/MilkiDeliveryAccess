using System;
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
                if (e is IOException && e.Source == "System.Net.Http")
                {
                    return true;
                }
            }

            return false;
        }
    }
}
