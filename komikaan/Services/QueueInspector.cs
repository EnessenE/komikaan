using RabbitMQ.Client;

namespace komikaan.Services
{
    /// <summary>
    /// What the broker says about the import queue: how much is waiting and whether anyone is
    /// consuming it.
    /// </summary>
    public sealed record QueueSnapshot(uint Messages, uint Consumers, string? Error);

    /// <summary>
    /// Reads the <c>harvesters</c> queue from RabbitMQ without needing the management plugin.
    /// </summary>
    /// <remarks>
    /// A passive declare is the cheapest honest answer: it asks the broker to describe the queue
    /// it already has and fails rather than creating one, so this can never mutate the topology.
    /// The connection is opened per call and times out quickly - this backs an ops endpoint that
    /// is called by hand, not a hot path.
    /// </remarks>
    public sealed class QueueInspector
    {
        private const string QueueName = "harvesters";
        private const string NotConfigured = "RabbitMQHost is not configured for this service";
        private static readonly TimeSpan BrokerTimeout = TimeSpan.FromSeconds(5);

        private readonly IConfiguration _configuration;
        private readonly ILogger<QueueInspector> _logger;

        public QueueInspector(IConfiguration configuration, ILogger<QueueInspector> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Exceptions",
            "AV1210:Catch a specific exception instead of Exception",
            Justification = "The broker can fail in transport-specific ways that should surface as an unavailable queue rather than a 500 on the ops endpoint.")]
        public async Task<QueueSnapshot> InspectAsync(CancellationToken cancellationToken)
        {
            var host = _configuration.GetValue<string>("RabbitMQHost");
            if (string.IsNullOrWhiteSpace(host))
            {
                return new QueueSnapshot(0, 0, NotConfigured);
            }

            try
            {
                return await ReadQueueAsync(host, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Could not inspect the {Queue} queue", QueueName);
                return new QueueSnapshot(0, 0, exception.Message);
            }
        }

        private async Task<QueueSnapshot> ReadQueueAsync(string host, CancellationToken cancellationToken)
        {
            var factory = new ConnectionFactory
            {
                HostName = host,
                UserName = _configuration.GetValue<string>("RabbitMQUsername") ?? "guest",
                Password = _configuration.GetValue<string>("RabbitMQPassword") ?? "guest",
                RequestedConnectionTimeout = BrokerTimeout
            };

            await using var connection = await factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);

            var queue = await channel.QueueDeclarePassiveAsync(QueueName, cancellationToken).ConfigureAwait(false);

            return new QueueSnapshot(queue.MessageCount, queue.ConsumerCount, null);
        }
    }
}
