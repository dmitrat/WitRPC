using OutWit.Communication.Processors;
using OutWit.Communication.Requests;
using OutWit.Communication.Serializers;
using OutWit.Communication.Utils;

namespace OutWit.Communication.Tests.Processors
{
    /// <summary>
    /// Two events of one name on one service each travel under their own contract. The contract
    /// used to be remembered by the event's name, so the last one read gave its id to both, and
    /// the clients of the other never heard theirs.
    /// </summary>
    [TestFixture]
    public sealed class RequestProcessorEventTests
    {
        #region Tests

        [Test]
        public void EventHidingOneOfItsBaseClassKeepsBothContractsTest()
        {
            var service = new HidingService();
            var callbacks = Listen(service);

            service.RaiseText("text");
            service.RaiseNumber(5);

            Assert.That(callbacks, Has.Count.EqualTo(2));
            Assert.That(callbacks[0].ContractId, Is.EqualTo(ContractIds.GetContractId(typeof(ITextEvents))));
            Assert.That(callbacks[1].ContractId, Is.EqualTo(ContractIds.GetContractId(typeof(INumberEvents))));
        }

        [Test]
        public void OwnEventBesideOneOfAnInterfaceKeepsTheClassContractTest()
        {
            var service = new OwnEventService();
            var callbacks = Listen(service);

            service.RaiseText("text");
            service.RaiseNumber(5);

            Assert.That(callbacks, Has.Count.EqualTo(2));
            Assert.That(callbacks[0].ContractId, Is.EqualTo(ContractIds.GetContractId(typeof(ITextEvents))));
            Assert.That(callbacks[1].ContractId, Is.EqualTo(ContractIds.GetContractId(typeof(OwnEventService))));
        }

        #endregion

        #region Tools

        private static List<WitRequest> Listen<TService>(TService service)
            where TService : class
        {
            var callbacks = new List<WitRequest>();
            var processor = new RequestProcessor<TService>(service);
            processor.ResetSerializer(new MessageSerializerJson());
            processor.Callback += request => callbacks.Add(request!);
            return callbacks;
        }

        #endregion

        #region Mock Contracts

        public delegate void TextEventHandler(string value);

        public delegate void NumberEventHandler(int value);

        public interface ITextEvents
        {
            event TextEventHandler Changed;
        }

        public interface INumberEvents
        {
            event NumberEventHandler Changed;
        }

        public class TextService : ITextEvents
        {
            public event TextEventHandler Changed = delegate { };

            public void RaiseText(string value) => Changed(value);
        }

        public sealed class HidingService : TextService, INumberEvents
        {
            public new event NumberEventHandler Changed = delegate { };

            public void RaiseNumber(int value) => Changed(value);
        }

        public sealed class OwnEventService : TextService
        {
            public new event NumberEventHandler Changed = delegate { };

            public void RaiseNumber(int value) => Changed(value);
        }

        #endregion
    }
}
