// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Options;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Text;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// Substitute Confluent producers for <see cref="GraphInboxProducer"/>, handed out in order, one per
/// producer it creates.
/// </summary>
internal sealed class SubstituteProducers
{
    private readonly Queue<IProducer<string, string>> _next = new();

    /// <summary>The producers handed out, in order.</summary>
    public List<IProducer<string, string>> Built { get; } = [];

    /// <summary>A producer whose calls all succeed unless set up otherwise.</summary>
    public IProducer<string, string> Add()
    {
        var producer = Substitute.For<IProducer<string, string>>();
        _next.Enqueue(producer);
        return producer;
    }

    /// <summary>An inbox producer over these producers.</summary>
    public GraphInboxProducer Inbox(KafkaOptions? options = null) => new(
        NullLogger<GraphInboxProducer>.Instance,
        Microsoft.Extensions.Options.Options.Create(options ?? new KafkaOptions { Address = "localhost:9092", ClientId = "core-instance" }),
        _ =>
        {
            var producer = _next.Dequeue();
            Built.Add(producer);
            return producer;
        });

    /// <summary>The messages produced on a producer, in order.</summary>
    public static List<Message<string, string>> Produced(IProducer<string, string> producer) =>
        producer.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IProducer<string, string>.Produce))
            .Select(call => (Message<string, string>)call.GetArguments()[1]!)
            .ToList();

    /// <summary>The bodies of the messages produced on a producer, in order.</summary>
    public static List<InboxEvent> Bodies(IProducer<string, string> producer) =>
        Produced(producer).Select(message => GraphJson.DeserializeInbox(Header(message, GraphHeaders.Type), message.Value)!).ToList();

    /// <summary>A header of a message.</summary>
    public static string Header(Message<string, string> message, string name) =>
        Encoding.UTF8.GetString(message.Headers.GetLastBytes(name));

    /// <summary>A commit timeout or a moved coordinator.</summary>
    public static KafkaRetriableException Retriable() => new(new Error(ErrorCode.RequestTimedOut, "commit timed out"));

    /// <summary>An error the transaction has to be aborted for.</summary>
    public static KafkaTxnRequiresAbortException RequiresAbort() => new(new Error(ErrorCode.MsgSizeTooLarge, "a message was not delivered"));

    /// <summary>A fatal error, e.g. a fenced producer.</summary>
    public static KafkaException Fatal() => new(new Error(ErrorCode.ProducerFenced, "fenced", isFatal: true));
}
