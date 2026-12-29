using System.Text;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Model;
using OutWit.Communication.Processors;
using OutWit.Communication.Requests;
using OutWit.Communication.Serializers;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Tests.Processors
{
    /// <summary>
    /// An argument that came and did not read, where the parameter cannot be null: the call is
    /// refused by name. Reflection used to make the type's default out of it, and the service ran
    /// with a number nobody sent.
    /// </summary>
    [TestFixture(false)]
    [TestFixture(true)]
    public sealed class RequestProcessorArgumentTests
    {
        #region Fields

        private readonly bool m_isComposite;

        private Counter m_counter = null!;

        #endregion

        #region Constructors

        public RequestProcessorArgumentTests(bool isComposite)
        {
            m_isComposite = isComposite;
        }

        #endregion

        #region Setup

        [SetUp]
        public void Setup()
        {
            m_counter = new Counter();
        }

        #endregion

        #region Refused Tests

        [TestCase("\"seven\"")]
        [TestCase("\"3\"")]
        [TestCase("1.5")]
        [TestCase("99999999999")]
        [TestCase("null")]
        public async Task ArgumentThatDoesNotReadIsBadRequestTest(string json)
        {
            var response = await CreateProcessor(new MessageSerializerJson())
                .Process(CreateRequest(nameof(ICounter.Add), typeof(int), Encoding.UTF8.GetBytes(json)));

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.BadRequest));
            Assert.That(response.ErrorMessage, Does.Contain("'pieces'").And.Contain("Int32"));
            Assert.That(m_counter.Calls, Is.Zero);
        }

        [Test]
        public async Task ArgumentThatDoesNotReadIsBadRequestForAMethodFoundByNameTest()
        {
            var request = CreateRequest(nameof(ICounter.Add), typeof(int), "\"seven\""u8.ToArray());
            request.MethodId = ContractIds.NONE;
            request.ParameterTypesByName = new[] { new ParameterType(typeof(int)) };

            var response = await CreateProcessor(new MessageSerializerJson()).Process(request);

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.BadRequest));
            Assert.That(response.ErrorMessage, Does.Contain("'pieces'"));
            Assert.That(m_counter.Calls, Is.Zero);
        }

        #endregion

        #region Accepted Tests

        [TestCase(SerializerType.Json)]
        [TestCase(SerializerType.MessagePack)]
        [TestCase(SerializerType.MemoryPack)]
        [TestCase(SerializerType.ProtoBuf)]
        public async Task DefaultValueIsAValueTest(SerializerType serializerType)
        {
            var serializer = Shared.GetSerializer(serializerType);
            var processor = CreateProcessor(serializer);

            var number = await processor.Process(CreateRequest(nameof(ICounter.Add), typeof(int), serializer.Serialize(0, typeof(int))));
            var flag = await processor.Process(CreateRequest(nameof(ICounter.Lock), typeof(bool), serializer.Serialize(false, typeof(bool))));
            var id = await processor.Process(CreateRequest(nameof(ICounter.Find), typeof(Guid), serializer.Serialize(Guid.Empty, typeof(Guid))));

            Assert.That(number.Status, Is.EqualTo(CommunicationStatus.Ok), number.ErrorMessage);
            Assert.That(flag.Status, Is.EqualTo(CommunicationStatus.Ok), flag.ErrorMessage);
            Assert.That(id.Status, Is.EqualTo(CommunicationStatus.Ok), id.ErrorMessage);
            Assert.That(m_counter.Calls, Is.EqualTo(3));
        }

        [Test]
        public async Task NullForAnOptionalValueReachesTheServiceTest()
        {
            var processor = CreateProcessor(new MessageSerializerJson());

            var empty = await processor.Process(CreateRequest(nameof(ICounter.AddOptional), typeof(int?), Array.Empty<byte>()));
            var json = await processor.Process(CreateRequest(nameof(ICounter.AddOptional), typeof(int?), "null"u8.ToArray()));

            Assert.That(empty.Status, Is.EqualTo(CommunicationStatus.Ok));
            Assert.That(json.Status, Is.EqualTo(CommunicationStatus.Ok));
            Assert.That(m_counter.Calls, Is.EqualTo(2));
        }

        /// <summary>
        /// A token does not serialize, so a client sends nothing in its place.
        /// </summary>
        [TestCase(SerializerType.Json)]
        [TestCase(SerializerType.MessagePack)]
        [TestCase(SerializerType.MemoryPack)]
        [TestCase(SerializerType.ProtoBuf)]
        public async Task CancellationTokenOfTheContractDoesNotStopTheCallTest(SerializerType serializerType)
        {
            using var source = new CancellationTokenSource();
            var serializer = Shared.GetSerializer(serializerType);
            var request = nameof(ICounter.Wait).CreateRequest(new object?[] { source.Token }, new[] { typeof(CancellationToken) }, serializer);
            request.MethodId = ContractIds.GetMethodId(typeof(ICounter), nameof(ICounter.Wait), new[] { typeof(CancellationToken) });

            var response = await CreateProcessor(serializer).Process(request);

            Assert.That(response.Status, Is.EqualTo(CommunicationStatus.Ok), response.ErrorMessage);
            Assert.That(m_counter.Calls, Is.EqualTo(1));
        }

        #endregion

        #region Tools

        private IRequestProcessor CreateProcessor(IMessageSerializer serializer)
        {
            IRequestProcessor processor = m_isComposite
                ? new CompositeRequestProcessor().Register<ICounter>(m_counter)
                : new RequestProcessor<ICounter>(m_counter);

            processor.ResetSerializer(serializer);
            return processor;
        }

        private static WitRequest CreateRequest(string method, Type parameterType, byte[] parameter)
        {
            return new WitRequest
            {
                InvocationId = Guid.NewGuid(),
                MethodName = method,
                MethodId = ContractIds.GetMethodId(typeof(ICounter), method, new[] { parameterType }),
                Parameters = new[] { parameter }
            };
        }

        #endregion

        #region Mock Contracts

        public interface ICounter
        {
            void Add(int pieces);

            void AddOptional(int? pieces);

            void Lock(bool isLocked);

            void Find(Guid id);

            void Wait(CancellationToken token);
        }

        private sealed class Counter : ICounter
        {
            public void Add(int pieces) => Calls++;

            public void AddOptional(int? pieces) => Calls++;

            public void Lock(bool isLocked) => Calls++;

            public void Find(Guid id) => Calls++;

            public void Wait(CancellationToken token) => Calls++;

            public int Calls { get; private set; }
        }

        #endregion
    }
}
