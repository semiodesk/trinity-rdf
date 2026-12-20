// LICENSE:
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//
// AUTHORS:
//
//  Moritz Eberl <moritz@semiodesk.com>
//
// Copyright (c) Semiodesk GmbH 2026

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Semiodesk.Trinity.Tests.Store
{
    /// <summary>
    /// Serves a JSON-LD context on the loopback interface and counts the requests it receives, so that a test can
    /// tell whether reading a document fetched it (#95).
    /// </summary>
    /// <remarks>
    /// The context maps <c>name</c> to <c>foaf:name</c>. Before the fix a document naming <see cref="Url"/> was read
    /// with it, which is how the request was seen to arrive.
    /// </remarks>
    public sealed class ContextServer : IDisposable
    {
        #region Members

        /// <summary>
        /// The context served at every path, as a document holding it under <c>@context</c>.
        /// </summary>
        public const string Context = "{ \"@context\": { \"name\": \"http://xmlns.com/foaf/0.1/name\" } }";

        private readonly HttpListener _listener = new HttpListener();

        private readonly Task _serving;

        private int _requests;

        /// <summary>
        /// The address of the context.
        /// </summary>
        public Uri Url { get; }

        /// <summary>
        /// The number of requests received so far.
        /// </summary>
        public int Requests => Volatile.Read(ref _requests);

        #endregion

        #region Constructors

        /// <summary>
        /// Starts serving on a free port.
        /// </summary>
        public ContextServer()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();

            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Url = new Uri($"http://localhost:{port}/contexts/test.jsonld");

            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();

            _serving = Task.Run(Serve);
        }

        #endregion

        #region Methods

        private void Serve()
        {
            byte[] body = Encoding.UTF8.GetBytes(Context);

            while (_listener.IsListening)
            {
                HttpListenerContext context;

                try
                {
                    context = _listener.GetContext();
                }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                    return;
                }

                Interlocked.Increment(ref _requests);

                context.Response.ContentType = "application/ld+json";
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
            }
        }

        /// <summary>
        /// Stops serving.
        /// </summary>
        public void Dispose()
        {
            _listener.Close();
            _serving.Wait(TimeSpan.FromSeconds(5));
        }

        #endregion
    }
}
