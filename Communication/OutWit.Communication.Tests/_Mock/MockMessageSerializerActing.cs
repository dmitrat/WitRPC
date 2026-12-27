using Microsoft.Extensions.Logging;
using OutWit.Communication.Interfaces;
using OutWit.Communication.Messages;
using OutWit.Communication.Serializers;

namespace OutWit.Communication.Tests.Mock
{
    /// <summary>
    /// Does something when a message is taken from the queue, before the client looks at it: a test's way to
    /// let the connection end while its last answer is still unread.
    /// </summary>
    public sealed class MockMessageSerializerActing : IMessageSerializer
    {
        #region Fields

        private readonly MessageSerializerMemoryPack m_serializer = new();

        #endregion

        #region IMessageSerializer

        public byte[] Serialize<T>(T message, ILogger? logger = null) where T : class
        {
            return m_serializer.Serialize(message, logger);
        }

        public byte[] Serialize(object message, Type type, ILogger? logger = null)
        {
            return m_serializer.Serialize(message, type, logger);
        }

        public T? Deserialize<T>(byte[] bytes, ILogger? logger = null) where T : class
        {
            var value = m_serializer.Deserialize<T>(bytes, logger);
            if (value is WitMessage message)
                Act(message.Type);

            return value;
        }

        public object? Deserialize(byte[] bytes, Type type, ILogger? logger = null)
        {
            return m_serializer.Deserialize(bytes, type, logger);
        }

        #endregion

        #region Properties

        /// <summary>What is done, by the type of the message.</summary>
        public Action<WitMessageType> Act { get; set; } = _ => { };

        #endregion
    }
}
