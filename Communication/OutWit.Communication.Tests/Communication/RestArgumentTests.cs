using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Castle.DynamicProxy;
using OutWit.Communication.Client.Authorization;
using OutWit.Communication.Client.Rest;
using OutWit.Communication.Interceptors;
using OutWit.Communication.Model;
using OutWit.Communication.Server.Rest;

namespace OutWit.Communication.Tests.Communication
{
    /// <summary>
    /// What a REST caller sends has to read as the type the contract declares. Anything else is
    /// answered with 400 and the parameter's name, and the service is never called: it used to run
    /// with the type's default, so <c>"seven"</c> or <c>1.5</c> ordered 0 pieces and the caller was
    /// told 200.
    /// </summary>
    [TestFixture]
    public sealed class RestArgumentTests
    {
        #region Fields

        private static readonly HttpClient m_http = new();

        private Shop m_shop = null!;

        private WitServerRest m_server = null!;

        private string m_url = null!;

        #endregion

        #region Setup

        [SetUp]
        public void Setup()
        {
            m_shop = new Shop();
            m_url = NextUrl();
            m_server = WitServerRestBuilder.Build(options =>
            {
                options.WithUrl(m_url);
                options.WithService<IShop>(m_shop);
                options.WithoutAuthorization();
            });
            m_server.StartWaitingForConnection();
        }

        [TearDown]
        public void TearDown()
        {
            m_server.Dispose();
        }

        #endregion

        #region Refused Tests

        [TestCase("Order?pieces=1.5", "pieces")]
        [TestCase("Order?pieces=99999999999", "pieces")]
        [TestCase("Order?pieces=seven", "pieces")]
        [TestCase("Order?pieces=true", "pieces")]
        [TestCase("Order?pieces=null", "pieces")]
        [TestCase("Order?pieces=", "pieces")]
        [TestCase("Pack?size=300", "size")]
        [TestCase("Pack?size=-1", "size")]
        [TestCase("Find?id=not-a-guid", "id")]
        [TestCase("Deliver?day=Someday", "day")]
        [TestCase("Deliver?day=", "day")]
        [TestCase("Discount?percent=1.5", "percent")]
        [TestCase("Gift?isWrapped=1", "isWrapped")]
        public async Task QueryValueThatDoesNotReadIsBadRequestTest(string query, string parameter)
        {
            using var response = await m_http.GetAsync(m_url + query);

            await ExpectRefusedAsync(response, parameter);
        }

        [TestCase("Order", "{\"pieces\":\"seven\"}", "pieces")]
        [TestCase("Order", "{\"pieces\":\"3\"}", "pieces")]
        [TestCase("Order", "{\"pieces\":1.5}", "pieces")]
        [TestCase("Order", "{\"pieces\":99999999999}", "pieces")]
        [TestCase("Order", "{\"pieces\":null}", "pieces")]
        [TestCase("Order", "[\"seven\"]", "pieces")]
        [TestCase("Order", "[{}]", "pieces")]
        [TestCase("Find", "{\"id\":\"not-a-guid\"}", "id")]
        [TestCase("Deliver", "{\"day\":\"Friday\"}", "day")]
        [TestCase("Discount", "{\"percent\":\"ten\"}", "percent")]
        [TestCase("Write", "{\"text\":5}", "text")]
        [TestCase("Send", "{\"parcel\":{\"Weight\":\"heavy\"}}", "parcel")]
        [TestCase("Send", "{\"parcel\":[1,2]}", "parcel")]
        public async Task BodyValueThatDoesNotReadIsBadRequestTest(string method, string json, string parameter)
        {
            using var response = await PostAsync(method, json);

            await ExpectRefusedAsync(response, parameter);
        }

        [Test]
        public async Task RefusalDoesNotRepeatALongValueTest()
        {
            using var response = await PostAsync("Order", $"{{\"pieces\":\"{new string('x', 100_000)}\"}}");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await response.Content.ReadAsStringAsync()).Length, Is.LessThan(1000));
        }

        #endregion

        #region Accepted Tests

        [TestCase("Order?pieces=3", "ordered 3")]
        [TestCase("Order?pieces=0", "ordered 0")]
        [TestCase("Order?pieces=-2147483648", "ordered -2147483648")]
        [TestCase("Pack?size=255", "packed 255")]
        [TestCase("Weigh?kilos=1.5", "weighed 1.5")]
        [TestCase("Weigh?kilos=2", "weighed 2")]
        [TestCase("Find?id=00112233-4455-6677-8899-aabbccddeeff", "found 00112233-4455-6677-8899-aabbccddeeff")]
        [TestCase("FindOptional?id=00112233-4455-6677-8899-aabbccddeeff", "found 00112233-4455-6677-8899-aabbccddeeff")]
        [TestCase("Deliver?day=Friday", "delivered on Friday")]
        [TestCase("Deliver?day=friday", "delivered on Friday")]
        [TestCase("Deliver?day=5", "delivered on Friday")]
        [TestCase("Discount?percent=10", "discount 10")]
        [TestCase("Discount?percent=null", "discount none")]
        [TestCase("Gift?isWrapped=true", "gift True")]
        [TestCase("Write?text=5", "wrote 5")]
        [TestCase("Write?text=", "wrote ")]
        public async Task QueryValueThatReadsReachesTheServiceTest(string query, string answer)
        {
            using var response = await m_http.GetAsync(m_url + query);

            await ExpectAnswerAsync(response, answer);
        }

        [TestCase("Order", "{\"pieces\":3}", "ordered 3")]
        [TestCase("Order", "[0]", "ordered 0")]
        [TestCase("Weigh", "{\"kilos\":2}", "weighed 2")]
        [TestCase("Deliver", "{\"day\":5}", "delivered on Friday")]
        [TestCase("Discount", "{\"percent\":null}", "discount none")]
        [TestCase("FindOptional", "{\"id\":null}", "found nothing")]
        [TestCase("Write", "{\"text\":null}", "wrote null")]
        [TestCase("Send", "{\"parcel\":{\"Weight\":7}}", "sent 7")]
        [TestCase("Send", "{\"parcel\":null}", "sent nothing")]
        public async Task BodyValueThatReadsReachesTheServiceTest(string method, string json, string answer)
        {
            using var response = await PostAsync(method, json);

            await ExpectAnswerAsync(response, answer);
        }

        /// <summary>
        /// An empty value for an optional GUID or date has always meant "none", and so has the
        /// word <c>null</c>, which is what the .NET client sends.
        /// </summary>
        [TestCase("FindOptional?id=")]
        [TestCase("FindOptional?id=null")]
        public async Task QueryWithoutAnOptionalGuidIsNoneTest(string query)
        {
            using var response = await m_http.GetAsync(m_url + query);

            await ExpectAnswerAsync(response, "found nothing");
        }

        /// <summary>
        /// A cancellation token does not travel: whatever stands in its place, the service gets
        /// one that is never cancelled.
        /// </summary>
        [TestCase("{\"pieces\":3,\"token\":null}")]
        [TestCase("{\"pieces\":3,\"token\":{}}")]
        [TestCase("[3,null]")]
        public async Task CancellationTokenOfTheContractIsNotAskedOfTheCallerTest(string json)
        {
            using var response = await PostAsync("OrderSlowly", json);

            await ExpectAnswerAsync(response, "ordered 3 slowly");
        }

        /// <summary>
        /// Whatever the .NET client sends for a contract's values reads at the server, in a body
        /// and in a query.
        /// </summary>
        [TestCase(RestClientRequestModes.PostOnly)]
        [TestCase(RestClientRequestModes.AllowGet)]
        public void EveryValueOfTheDotNetClientReadsTest(RestClientRequestModes mode)
        {
            var client = new WitClientRest(
                new RestClientTransportOptions { Host = (HostInfo?)m_url, Mode = mode },
                new AccessTokenProviderPlain());
            var shop = new ProxyGenerator().CreateInterfaceProxyWithoutTarget<IShop>(new RequestInterceptorDynamic(client, true, typeof(IShop)));
            var id = Guid.NewGuid();
            using var source = new CancellationTokenSource();

            Assert.That(shop.Order(0), Is.EqualTo("ordered 0"));
            Assert.That(shop.OrderSlowly(3, source.Token), Is.EqualTo("ordered 3 slowly"));
            Assert.That(shop.Pack(255), Is.EqualTo("packed 255"));
            Assert.That(shop.Weigh(1.5), Is.EqualTo("weighed 1.5"));
            Assert.That(shop.Find(id), Is.EqualTo($"found {id}"));
            Assert.That(shop.FindOptional(id), Is.EqualTo($"found {id}"));
            Assert.That(shop.FindOptional(null), Is.EqualTo("found nothing"));
            Assert.That(shop.Deliver(DayOfWeek.Friday), Is.EqualTo("delivered on Friday"));
            Assert.That(shop.Discount(10), Is.EqualTo("discount 10"));
            Assert.That(shop.Discount(null), Is.EqualTo("discount none"));
            Assert.That(shop.Gift(true), Is.EqualTo("gift True"));
            Assert.That(shop.Write("5"), Is.EqualTo("wrote 5"));
            Assert.That(shop.Send(new Parcel { Weight = 7 }), Is.EqualTo("sent 7"));
            Assert.That(shop.Send(null), Is.EqualTo("sent nothing"));
        }

        #endregion

        #region Tools

        private async Task<HttpResponseMessage> PostAsync(string method, string json)
        {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            return await m_http.PostAsync(m_url + method, content);
        }

        private async Task ExpectRefusedAsync(HttpResponseMessage response, string parameter)
        {
            var body = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
            Assert.That(m_shop.Calls, Is.Zero, "the service was called");

            using var document = JsonDocument.Parse(body);
            Assert.That(document.RootElement.GetProperty("status").GetString(), Is.EqualTo("BadRequest"));
            Assert.That(document.RootElement.GetProperty("error").GetString(), Does.Contain($"'{parameter}'"));
        }

        private static async Task ExpectAnswerAsync(HttpResponseMessage response, string answer)
        {
            var body = await response.Content.ReadAsStringAsync();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
            Assert.That(JsonSerializer.Deserialize<string>(body), Is.EqualTo(answer));
        }

        private static string NextUrl()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/api/";
        }

        #endregion

        #region Mock Contracts

        public interface IShop
        {
            string Order(int pieces);

            string OrderSlowly(int pieces, CancellationToken token);

            string Pack(byte size);

            string Weigh(double kilos);

            string Find(Guid id);

            string FindOptional(Guid? id);

            string Deliver(DayOfWeek day);

            string Discount(int? percent);

            string Gift(bool isWrapped);

            string Write(string? text);

            string Send(Parcel? parcel);
        }

        public sealed class Parcel
        {
            public int Weight { get; set; }
        }

        private sealed class Shop : IShop
        {
            public string Order(int pieces) => Answer($"ordered {pieces}");

            public string OrderSlowly(int pieces, CancellationToken token) => Answer($"ordered {pieces}{(token.CanBeCanceled ? "" : " slowly")}");

            public string Pack(byte size) => Answer($"packed {size}");

            public string Weigh(double kilos) => Answer(FormattableString.Invariant($"weighed {kilos}"));

            public string Find(Guid id) => Answer($"found {id}");

            public string FindOptional(Guid? id) => Answer($"found {id?.ToString() ?? "nothing"}");

            public string Deliver(DayOfWeek day) => Answer($"delivered on {day}");

            public string Discount(int? percent) => Answer($"discount {percent?.ToString() ?? "none"}");

            public string Gift(bool isWrapped) => Answer($"gift {isWrapped}");

            public string Write(string? text) => Answer($"wrote {text ?? "null"}");

            public string Send(Parcel? parcel) => Answer($"sent {parcel?.Weight.ToString() ?? "nothing"}");

            private string Answer(string text)
            {
                Calls++;
                return text;
            }

            public int Calls { get; private set; }
        }

        #endregion
    }
}
