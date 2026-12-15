// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Shouldly;
using Gaeco.Instance.Api.Options;
using Microsoft.Extensions.Configuration;

namespace Gaeco.Instance.Api.Tests.Utilities;

public class KafkaOptionsTests
{
    /// <summary>The address binds from the section Kafka.</summary>
    [Fact]
    public void KafkaOptions_Binding_TakesTheAddress()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Kafka:Address"] = "broker:29092" })
            .Build();

        var options = configuration.GetSection(KafkaOptions.Kafka).Get<KafkaOptions>()!;

        options.Address.ShouldBe("broker:29092");
    }

    /// <summary>
    /// The broker accepts only logged-in apps, so address and login are required.
    /// </summary>
    [Fact]
    public void KafkaOptions_Validation_RequiresTheLogin()
    {
        static bool IsValid(KafkaOptions options) => System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            options, new System.ComponentModel.DataAnnotations.ValidationContext(options), null, validateAllProperties: true);
        static KafkaOptions Valid() => new()
        {
            Address = "broker:29092", ClientId = "core-instance", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };

        IsValid(Valid()).ShouldBeTrue();
        var withoutSecret = Valid();
        withoutSecret.ClientSecret = null;
        IsValid(withoutSecret).ShouldBeFalse();
        var withoutClient = Valid();
        withoutClient.ClientId = "";
        IsValid(withoutClient).ShouldBeFalse();
    }

    /// <summary>A missing login names the variables the AppOrchestrator sets.</summary>
    [Fact]
    public void KafkaOptions_Validation_NamesTheMissingVariables()
    {
        var options = new KafkaOptions { Address = "broker:29092", TokenEndpoint = "http://keycloak/token" };
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();

        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            options, new System.ComponentModel.DataAnnotations.ValidationContext(options), results, validateAllProperties: true);

        results.Select(result => result.ErrorMessage!.Split(' ')[0]).ShouldBe(["KEYCLOAK_CLIENT_ID", "KEYCLOAK_CLIENT_SECRET"], ignoreOrder: true);
    }

    /// <summary>The login comes from KEYCLOAK_CLIENT_ID and KEYCLOAK_CLIENT_SECRET, the rest from the section Kafka.</summary>
    [Fact]
    public void KafkaOptions_Read_TakesTheLoginFromTheKeycloakClientVariables()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kafka:Address"] = "broker:29092",
                ["KEYCLOAK_CLIENT_ID"] = "core-instance",
                ["KEYCLOAK_CLIENT_SECRET"] = "secret",
            })
            .Build();

        var options = KafkaOptions.Read(configuration);

        (options.Address, options.ClientId, options.ClientSecret).ShouldBe(("broker:29092", "core-instance", "secret"));
    }

    /// <summary>
    /// The broker takes the access token of the client's service account; the scope "kafka" adds the
    /// audience the broker requires.
    /// </summary>
    [Fact]
    public void KafkaOptions_ApplyLogin_LogsInWithTheClientsServiceAccount()
    {
        var options = new KafkaOptions
        {
            Address = "broker:29092", ClientId = "core-instance", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };
        var config = new Confluent.Kafka.ConsumerConfig();

        options.ApplyLogin(config);

        config.SecurityProtocol.ShouldBe(Confluent.Kafka.SecurityProtocol.SaslPlaintext);
        config.SaslMechanism.ShouldBe(Confluent.Kafka.SaslMechanism.OAuthBearer);
        config.SaslOauthbearerMethod.ShouldBe(Confluent.Kafka.SaslOauthbearerMethod.Oidc);
        (config.SaslOauthbearerClientId, config.SaslOauthbearerClientSecret, config.SaslOauthbearerTokenEndpointUrl, config.SaslOauthbearerScope)
            .ShouldBe(("core-instance", "secret", "http://keycloak/token", "kafka"));
    }

    /// <summary>Without a token endpoint (a test broker) no login is added.</summary>
    [Fact]
    public void KafkaOptions_ApplyLogin_AddsNothingWithoutATokenEndpoint()
    {
        var config = new Confluent.Kafka.ConsumerConfig();

        new KafkaOptions { Address = "broker:29092", ClientId = "core-instance" }.ApplyLogin(config);

        config.SecurityProtocol.ShouldBeNull();
    }

    /// <summary>The broker lets an app use only the consumer groups that start with its client id and a dot.</summary>
    [Fact]
    public void KafkaOptions_ConsumerGroup_StartsWithTheClientId()
    {
        new KafkaOptions { Address = "broker:29092", ClientId = "core-instance" }.ConsumerGroup("graph-changes")
            .ShouldBe("core-instance.graph-changes");
    }

    /// <summary>
    /// The service writes only its inbox, under its module name (its full client id),
    /// with a transactional id under its client id.
    /// </summary>
    [Fact]
    public void KafkaOptions_TheInbox_IsUnderTheModuleName()
    {
        var options = new KafkaOptions { Address = "broker:29092", ClientId = "core-instance" };

        options.Module.ShouldBe("core-instance");
        options.GraphInbox.ShouldBe("ekkodale.gaeco.graph.inbox.core-instance");
        options.InboxTransactionalId.ShouldBe("core-instance.graph-inbox");
    }

    /// <summary>librdkafka keeps a few MB per client instead of its defaults of 64 MB ahead and 1 GB queued.</summary>
    [Fact]
    public void KafkaOptions_LimitBuffers_BoundsWhatLibrdkafkaHolds()
    {
        var consumer = new Confluent.Kafka.ConsumerConfig();
        var producer = new Confluent.Kafka.ProducerConfig();

        KafkaOptions.LimitBuffers(consumer);
        KafkaOptions.LimitBuffers(producer);

        consumer.FetchMaxBytes.ShouldBe(4 * 1024 * 1024);
        consumer.MaxPartitionFetchBytes.ShouldBe(4 * 1024 * 1024);
        consumer.QueuedMaxMessagesKbytes.ShouldBe(8 * 1024);
        producer.QueueBufferingMaxKbytes.ShouldBe(64 * 1024);
        // The largest message still fits into the queue of a producer.
        (producer.QueueBufferingMaxKbytes!.Value * 1024L).ShouldBeGreaterThan(KafkaOptions.MessageMaxBytes);
        producer.MessageMaxBytes.ShouldBe(KafkaOptions.MessageMaxBytes);
    }
}
