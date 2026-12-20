using Microsoft.Extensions.Logging;

namespace OutWit.Communication.Tests.Mock
{
    /// <summary>
    /// Does something when a certain line is logged: a test's way to a moment between two statements.
    /// </summary>
    public sealed class MockLoggerActing : ILogger
    {
        #region Fields

        private readonly string m_line;

        #endregion

        #region Constructors

        public MockLoggerActing(string line)
        {
            m_line = line;
        }

        #endregion

        #region ILogger

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception) == m_line)
                Act();
        }

        #endregion

        #region Properties

        /// <summary>What is done.</summary>
        public Action Act { get; set; } = () => { };

        #endregion
    }
}
