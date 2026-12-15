// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints;
using FluentValidation;
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Dto.Request;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>What the endpoints writing several instances at once share.</summary>
internal static class InstanceBatch
{
    /// <summary>The most instances one request writes.</summary>
    public const int MaxInstances = 500;

    /// <summary>Requires a list of 1 to <see cref="MaxInstances"/> instances, each with an id, each once.</summary>
    public static IRuleBuilderOptions<TRequest, List<TItem>> Instances<TRequest, TItem>(this IRuleBuilder<TRequest, List<TItem>> rule, Func<TItem, string> id) =>
        rule.NotNull().WithMessage(BodyRequired.Message)
            .Must(list => list is null || list.Count is > 0 and <= MaxInstances).WithMessage($"Between 1 and {MaxInstances} instances are required.")
            .Must(list => list is null || list.All(item => item is not null && !string.IsNullOrWhiteSpace(id(item)))).WithMessage("Every instance needs an id.")
            .Must(list => list is null || list.Where(item => item is not null).Select(id).Distinct(StringComparer.Ordinal).Count() == list.Count)
            .WithMessage("An instance is listed twice.");

    /// <summary>The instances as the caller reads them, by id; the message of the first one the use case does not hold.</summary>
    public static async Task<(Dictionary<string, InstanceMetadataResult> Instances, string? NotFound)> ReadAsync(
        IInstanceMetadataService metadata, Guid useCaseId, IReadOnlyList<string> ids, string token, CancellationToken ct)
    {
        var found = (await metadata.GetMetadataAsync(useCaseId, ids, token, ct)).ToDictionary(i => i.Metadata.Id, StringComparer.Ordinal);
        var missing = ids.FirstOrDefault(id => !found.ContainsKey(id));
        return (found, missing is null ? null : new NotFoundException(typeof(InstanceMetaData), missing).Message);
    }
}

public class UpdateInstancesRequest : UseCaseRequest
{
    /// <summary>The updates, one per instance.</summary>
    [FromBody]
    public List<InstanceUpdate> Instances { get; set; } = null!;
}

public class UpdateInstancesRequestValidator : Validator<UpdateInstancesRequest>
{
    /// <summary>Requires 1 to <see cref="InstanceBatch.MaxInstances"/> instances, each once.</summary>
    public UpdateInstancesRequestValidator() => RuleFor(r => r.Instances).Instances(i => i.Id);
}

public class UpdateInstancesEndpoint(IInstanceMetadataService metadata, IInstanceManagementService instances)
    : Endpoint<UpdateInstancesRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Put("/{useCaseId}/Instances");
        Description(b => b
            .WithName("UpdateInstances")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Updates several nodes with the values that changed, each based on the version the client loaded, as one change batch: the event router applies all or none.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the batch id (one instance: the event id) the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status404NotFound] = "The use case holds no instance with one of the ids; nothing was recorded.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(UpdateInstancesRequest req, CancellationToken ct)
    {
        var token = HttpContext.BearerToken();
        var (found, notFound) = await InstanceBatch.ReadAsync(metadata, RouteUseCase.Parse(req.UseCaseId), [.. req.Instances.Select(i => i.Id)], token, ct);
        if (notFound is not null)
        {
            await Send.NotFoundMessageAsync(notFound, ct);
            return;
        }

        var result = await instances.UpdateAllAsync(RouteUseCase.Parse(req.UseCaseId), [.. req.Instances.Select(update => new UpdateInstanceCommand
        {
            Instance = found[update.Id].Metadata,
            Name = update.Name,
            Properties = update.Properties,
            BasedOn = update.Version,
        })], token, ct);

        await Send.WriteResultAsync(result, ct);
    }
}

public class DeleteInstancesRequest : UseCaseRequest
{
    /// <summary>The instances to delete.</summary>
    [FromBody]
    public List<InstanceToDelete> Instances { get; set; } = null!;
}

public class DeleteInstancesRequestValidator : Validator<DeleteInstancesRequest>
{
    /// <summary>Requires 1 to <see cref="InstanceBatch.MaxInstances"/> instances, each once.</summary>
    public DeleteInstancesRequestValidator() => RuleFor(r => r.Instances).Instances(i => i.Id);
}

public class DeleteInstancesEndpoint(IInstanceMetadataService metadata, IInstanceManagementService instances)
    : Endpoint<DeleteInstancesRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/delete");
        Description(b => b
            .WithName("DeleteInstances")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Deletes several instances as one change batch (NodeDeleted each): the event router applies all or none. An instance is deleted for good once no source knows it any more; while another source, e.g. an import, still does, it stays. OtherSources names the other sources of each instance's values.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the batch id (one instance: the event id) the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status404NotFound] = "The use case holds no instance with one of the ids; nothing was recorded.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(DeleteInstancesRequest req, CancellationToken ct)
    {
        var token = HttpContext.BearerToken();
        var (found, notFound) = await InstanceBatch.ReadAsync(metadata, RouteUseCase.Parse(req.UseCaseId), [.. req.Instances.Select(i => i.Id)], token, ct);
        if (notFound is not null)
        {
            await Send.NotFoundMessageAsync(notFound, ct);
            return;
        }

        var result = await instances.DeleteAllAsync(RouteUseCase.Parse(req.UseCaseId),
            [.. req.Instances.Select(instance => found[instance.Id])], token, ct);
        await Send.WriteResultAsync(result, ct);
    }
}
