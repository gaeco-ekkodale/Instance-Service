// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;
using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.Instance.Infrastructure.Options;

namespace Gaeco.Instance.Api.Options;

/// <summary>
/// Kafka configuration. Only what differs between environments is configurable: the broker address
/// and the login. Everything else - topics, consumer groups, offsets, timeouts - is fixed in code or
/// follows from the event contract, because changing it is never an environment decision. The state
/// topics read are those of the use cases the use case projection holds that are assigned to the
/// service.
/// </summary>
public class KafkaOptions
{
    /// <summary>
    /// The name of the configuration section for Kafka settings.
    /// </summary>
    public const string Kafka = "Kafka";

    /// <summary>
    /// Gets or sets the Kafka broker address, shared by all consumers and producers including the
    /// guideline and ontology projections.
    /// </summary>
    [Required]
    public string Address { get; set; } = string.Empty;

    /// <summary>
    /// The service's Keycloak client (<see cref="KeycloakOptions.ClientIdKey"/>), which it logs in to
    /// the broker with. The broker lets the service write only its own topics and use only the
    /// consumer groups starting with this id.
    /// </summary>
    [Required(ErrorMessage = $"{KeycloakOptions.ClientIdKey} is not set: the service's Keycloak client, which the AppOrchestrator sets.")]
    public string? ClientId { get; set; }

    /// <summary>The secret of <see cref="ClientId"/> (<see cref="KeycloakOptions.ClientSecretKey"/>).</summary>
    [Required(ErrorMessage = $"{KeycloakOptions.ClientSecretKey} is not set: the secret of the service's Keycloak client, which the AppOrchestrator sets.")]
    public string? ClientSecret { get; set; }

    /// <summary>The Keycloak token endpoint: <c>&lt;keycloak&gt;/realms/&lt;realm&gt;/protocol/openid-connect/token</c>.</summary>
    [Required]
    public string? TokenEndpoint { get; set; }

    /// <summary>
    /// The options of the section <see cref="Kafka"/> with the login from
    /// <see cref="KeycloakOptions.ClientIdKey"/> and <see cref="KeycloakOptions.ClientSecretKey"/>.
    /// </summary>
    public static KafkaOptions Read(IConfiguration configuration)
    {
        var options = configuration.GetSection(Kafka).Get<KafkaOptions>() ?? new KafkaOptions();
        options.ReadClient(configuration);
        return options;
    }

    /// <summary>Takes the login from <see cref="KeycloakOptions.ClientIdKey"/> and <see cref="KeycloakOptions.ClientSecretKey"/>.</summary>
    public void ReadClient(IConfiguration configuration)
    {
        ClientId = configuration[KeycloakOptions.ClientIdKey];
        ClientSecret = configuration[KeycloakOptions.ClientSecretKey];
    }

    /// <summary>A consumer group of the service: the client id, a dot and the name.</summary>
    public string ConsumerGroup(string name) => $"{ClientId}.{name}";

    /// <summary>
    /// The <c>transactional.id</c> of the producer that writes the service's inbox: the client id, a
    /// dot and the purpose. Fixed, so a restart aborts what a crashed producer left open.
    /// </summary>
    public string InboxTransactionalId => $"{ClientId}.graph-inbox";

    /// <summary>
    /// The module name: the client id. The event router takes it from the inbox topic; the effective
    /// source of every change the service writes is this module.
    /// </summary>
    public string Module => ClientId ?? string.Empty;

    /// <summary>
    /// The service's inbox: the graph changes made through its REST API go there, and the event
    /// router applies them. The PluginHost creates it.
    /// </summary>
    public string GraphInbox => GraphTopics.Inbox(Module);

    /// <summary>
    /// Adds the login to the broker: an access token of the client's service account with the
    /// scope "kafka". Without a token endpoint nothing is added (e.g. a test broker without login).
    /// </summary>
    public void ApplyLogin(ClientConfig config)
    {
        if (string.IsNullOrEmpty(TokenEndpoint))
            return;

        config.SecurityProtocol = SecurityProtocol.SaslPlaintext;
        config.SaslMechanism = SaslMechanism.OAuthBearer;
        config.SaslOauthbearerMethod = SaslOauthbearerMethod.Oidc;
        config.SaslOauthbearerTokenEndpointUrl = TokenEndpoint;
        config.SaslOauthbearerClientId = ClientId;
        config.SaslOauthbearerClientSecret = ClientSecret;
        config.SaslOauthbearerScope = "kafka";
    }

    /// <summary>
    /// Maximum message size in bytes for both producer and consumer. Matches the broker's
    /// <c>message.max.bytes</c>.
    /// </summary>
    public const int MessageMaxBytes = 52428800;

    /// <summary>
    /// The most a consumer fetches at once, per partition and in all. A message larger than this
    /// still arrives whole: the broker sends the first batch of a fetch however large it is, up to
    /// librdkafka's <c>receive.message.max.bytes</c> (100 MB).
    /// </summary>
    public const int FetchMaxBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The most a consumer keeps fetched ahead, in KB. librdkafka would otherwise prefetch up to
    /// 64 MB per consumer; a batch of 2,000 state messages is about 2 MB.
    /// </summary>
    public const int QueuedMaxMessagesKbytes = 8 * 1024;

    /// <summary>
    /// The most a producer queues before the broker has it, in KB; librdkafka allows 1 GB. Larger
    /// than <see cref="MessageMaxBytes"/>, so the largest message still fits.
    /// </summary>
    public const int QueueBufferingMaxKbytes = 64 * 1024;

    /// <summary>Bounds the memory librdkafka keeps for a consumer: what it fetches at once and ahead.</summary>
    public static void LimitBuffers(ConsumerConfig config)
    {
        config.MaxPartitionFetchBytes = FetchMaxBytes;
        config.FetchMaxBytes = FetchMaxBytes;
        config.QueuedMaxMessagesKbytes = QueuedMaxMessagesKbytes;
    }

    /// <summary>Bounds the memory librdkafka keeps for a producer: what waits to be sent.</summary>
    public static void LimitBuffers(ProducerConfig config)
    {
        config.MessageMaxBytes = MessageMaxBytes;
        config.QueueBufferingMaxKbytes = QueueBufferingMaxKbytes;
    }
}
