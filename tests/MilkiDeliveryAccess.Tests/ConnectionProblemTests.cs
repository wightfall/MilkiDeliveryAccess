using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Updating;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class ConnectionProblemTests
    {
        public static IEnumerable<object[]> Cases()
        {
            var socket = new SocketException((int)SocketError.ConnectionReset);
            yield return new object[] { socket, true };
            yield return new object[] { new IOException("Unable to read data", socket), true };
            yield return new object[] { new HttpRequestException("No such host", socket), true };
            yield return new object[] { new HttpRequestException("sending", new IOException("ended early")), true };
            yield return new object[] { new IOException("unexpected EOF") { Source = "System.Net.Security" }, true };
            yield return new object[] { new TaskCanceledException(), true };
            yield return new object[] { new HttpRequestException("404 (Not Found)"), false };
            yield return new object[] { new IOException("There is not enough space on the disk."), false };
            yield return new object[] { new UnauthorizedAccessException(), false };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void Is_OnlyForConnectionErrors(Exception error, bool expected)
        {
            Assert.Equal(expected, ConnectionProblem.Is(error));
        }

        private sealed class FailingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                throw new HttpRequestException("No such host", new SocketException((int)SocketError.HostNotFound));
        }

        private sealed class NotFoundHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        [Fact]
        public void Describe_LeavesOutWhatWasAlreadySaid()
        {
            var error = new HttpRequestException(
                "Connection refused. (127.0.0.1:9)",
                new Exception("Connection refused.", new Exception("Other cause.")));
            Assert.Equal("Connection refused. (127.0.0.1:9) Other cause.", ConnectionProblem.Describe(error));
        }

        [Fact]
        public async Task UpdateCheck_SaysWhenTheConnectionFailed()
        {
            using var offline = new HttpClient(new FailingHandler());
            var result = await new GitHubUpdateChecker(httpClient: offline).CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo);
            Assert.False(result.Success);
            Assert.True(result.ConnectionFailed);
            Assert.StartsWith("No such host ", result.ErrorDetails);

            using var notFound = new HttpClient(new NotFoundHandler());
            result = await new GitHubUpdateChecker(httpClient: notFound).CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo);
            Assert.False(result.Success);
            Assert.False(result.ConnectionFailed);
        }
    }
}
