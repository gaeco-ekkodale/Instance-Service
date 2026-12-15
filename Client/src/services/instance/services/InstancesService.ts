// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/* generated using openapi-typescript-codegen -- do not edit */
/* istanbul ignore file */
/* tslint:disable */
/* eslint-disable */
import type { InstanceService_Api_Dto_GraphOverview } from '../models/InstanceService_Api_Dto_GraphOverview';
import type { InstanceService_Api_Dto_Neighbourhood } from '../models/InstanceService_Api_Dto_Neighbourhood';
import type { InstanceService_Api_Dto_Graph } from '../models/InstanceService_Api_Dto_Graph';
import type { InstanceService_Api_Dto_InstanceCard } from '../models/InstanceService_Api_Dto_InstanceCard';
import type { InstanceService_Api_Dto_Metadata } from '../models/InstanceService_Api_Dto_Metadata';
import type { InstanceService_Api_Dto_Request_CreateInstance } from '../models/InstanceService_Api_Dto_Request_CreateInstance';
import type { InstanceService_Api_Dto_GraphWriteResponse } from '../models/InstanceService_Api_Dto_GraphWriteResponse';
import type { InstanceService_Api_Dto_Request_InstanceUpdate } from '../models/InstanceService_Api_Dto_Request_InstanceUpdate';
import type { InstanceService_Api_Dto_Request_InstanceToDelete } from '../models/InstanceService_Api_Dto_Request_InstanceToDelete';
import type { InstanceService_Api_Dto_Request_UpdateInstance } from '../models/InstanceService_Api_Dto_Request_UpdateInstance';
import type { InstanceService_Api_Dto_BoardPositions } from '../models/InstanceService_Api_Dto_BoardPositions';
import type { InstanceService_Api_Dto_Request_SavePositions } from '../models/InstanceService_Api_Dto_Request_SavePositions';
import type { InstanceService_Api_Dto_SavedPositions } from '../models/InstanceService_Api_Dto_SavedPositions';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class InstancesService {
    /**
     * Gets the graph of all nodes and relations regarding the use case and user groups.
     * @param useCaseId The id of the use case to filter.
     * @returns InstanceService_Api_Dto_Graph The graph of basic instance information and relations.
     * @throws ApiError
     */
    public static getGraph(
        useCaseId: string,
    ): CancelablePromise<InstanceService_Api_Dto_Graph> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/graph',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets the graph of all nodes and relations fitting the query.
     * @param useCaseId The id of the use case to filter.
     * @param query The query used to filter the results.
     * @returns InstanceService_Api_Dto_Graph The graph of basic instance information and relations.
     * @throws ApiError
     */
    public static getFilteredGraph(
        useCaseId: string,
        query?: string,
    ): CancelablePromise<InstanceService_Api_Dto_Graph> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/filteredGraph',
            path: {
                'useCaseId': useCaseId,
            },
            query: {
                'query': query,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Update a node by id with given data.
     * @param useCaseId The use case ID.
     * @param instanceId The id of the node to update.
     * @param requestBody The changed values and the version they are based on.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded (202), or nothing changed (200).
     * @throws ApiError
     */
    public static updateInstance(
        useCaseId: string,
        instanceId: string,
        requestBody?: InstanceService_Api_Dto_Request_UpdateInstance,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/{useCaseId}/Instances/{instanceId}',
            path: {
                'useCaseId': useCaseId,
                'instanceId': instanceId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Get the metadata of a node by id.
     * @param instanceId The id of the node to get metadata from.
     * @param useCaseId The id of the use case to filter.
     * @returns InstanceService_Api_Dto_Metadata The metadata of the node.
     * @throws ApiError
     */
    public static getInstance(
        instanceId: string,
        useCaseId: string,
    ): CancelablePromise<InstanceService_Api_Dto_Metadata> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/{instanceId}',
            path: {
                'instanceId': instanceId,
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Deletes an instance with the specified Id (NodeDeleted): for good once no source knows it any more; while another source, e.g. an import, still does, it stays.
     * @param useCaseId The use case ID.
     * @param instanceId The id of the instance to be deleted.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded for the event router, with the other sources of the instance's values.
     * @throws ApiError
     */
    public static deleteInstance(
        useCaseId: string,
        instanceId: string,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/{useCaseId}/Instances/{instanceId}',
            path: {
                'useCaseId': useCaseId,
                'instanceId': instanceId,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Updates several nodes with the values that changed, as one change batch: the event router applies all or none.
     * @param useCaseId The use case ID.
     * @param requestBody The updates, one per instance.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded (202) with the batch id, or nothing changed (200).
     * @throws ApiError
     */
    public static updateInstances(
        useCaseId: string,
        requestBody: Array<InstanceService_Api_Dto_Request_InstanceUpdate>,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/{useCaseId}/Instances',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `Unauthorized`,
                404: `The use case holds no instance with one of the ids; nothing was recorded.`,
            },
        });
    }
    /**
     * Deletes several instances as one change batch (NodeDeleted each): the event router applies all or none.
     * @param useCaseId The use case ID.
     * @param requestBody The instances.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded for the event router, with the batch id and the other sources of the instances' values.
     * @throws ApiError
     */
    public static deleteInstances(
        useCaseId: string,
        requestBody: Array<InstanceService_Api_Dto_Request_InstanceToDelete>,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances/delete',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `Unauthorized`,
                404: `The use case holds no instance with one of the ids; nothing was recorded.`,
            },
        });
    }
    /**
     * Restores an archived instance.
     * @param useCaseId The use case ID.
     * @param instanceId The id of the archived instance.
     * @param version The version of the archived instance the client loaded.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded for the event router.
     * @throws ApiError
     */
    public static restoreInstance(
        useCaseId: string,
        instanceId: string,
        version?: number,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances/{instanceId}/restore',
            path: {
                'useCaseId': useCaseId,
                'instanceId': instanceId,
            },
            query: {
                'version': version,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * The archived instances of a use case the caller may read, the most recently archived first.
     * @param useCaseId The use case ID.
     * @param take The most instances returned, 500 by default.
     * @returns InstanceService_Api_Dto_Metadata The metadata of the archived instances, with their version.
     * @throws ApiError
     */
    public static getArchivedInstances(
        useCaseId: string,
        take?: number,
    ): CancelablePromise<Array<InstanceService_Api_Dto_Metadata>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/archived',
            path: {
                'useCaseId': useCaseId,
            },
            query: {
                'take': take,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Create an instance node with given data.
     * @param useCaseId The use case ID.
     * @param requestBody The data to create the node with.
     * @returns InstanceService_Api_Dto_GraphWriteResponse Recorded, with the id of the new node.
     * @throws ApiError
     */
    public static createInstance(
        useCaseId: string,
        requestBody?: InstanceService_Api_Dto_Request_CreateInstance,
    ): CancelablePromise<InstanceService_Api_Dto_GraphWriteResponse> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets the cards of the given instances, at most 200: a few values and how much is filled in. Instances without metadata, and those the caller may not read, are left out.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The IDs of the instances whose cards are read, provided in the request body.
     * @returns InstanceService_Api_Dto_InstanceCard The cards of the instances.
     * @throws ApiError
     */
    public static getInstanceCards(
        useCaseId: string,
        requestBody?: Array<string>,
    ): CancelablePromise<Array<InstanceService_Api_Dto_InstanceCard>> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances/cards',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Get the metadata of multiple Nodes by id.
     * @param useCaseId The id of the use case to filter.
     * @param requestBody The ids of the nodes to get metadata from, provided in the request body.
     * @returns InstanceService_Api_Dto_Metadata The metadata of the nodes inside a enumerable.
     * @throws ApiError
     */
    public static getInstancesMetadata(
        useCaseId: string,
        requestBody?: Array<string>,
    ): CancelablePromise<Array<InstanceService_Api_Dto_Metadata>> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances/metadata',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets the instances of some classifications with every relation that touches them. Classifications without a right in the use case are left out.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param classificationIds The classifications whose instances are read; repeat the parameter for several.
     * @returns InstanceService_Api_Dto_Graph The part of the graph made of these classifications.
     * @throws ApiError
     */
    public static getClassesGraph(
        useCaseId: string,
        classificationIds: Array<string>,
    ): CancelablePromise<InstanceService_Api_Dto_Graph> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/graph/classes',
            path: {
                'useCaseId': useCaseId,
            },
            query: {
                'classificationIds': classificationIds,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets the classifications of the graph with their number of instances, and the relations between them counted per predicate.
     * @param useCaseId The id of the use case, bound from the route only.
     * @returns InstanceService_Api_Dto_GraphOverview The overview of the graph.
     * @throws ApiError
     */
    public static getGraphOverview(
        useCaseId: string,
    ): CancelablePromise<InstanceService_Api_Dto_GraphOverview> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/graph/overview',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets an instance with its direct neighbours, ordered by name, and the relations between it and them.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param instanceId The id of the instance, bound from the route only.
     * @param limit The most neighbours returned, DefaultLimit if not given.
     * @returns InstanceService_Api_Dto_Neighbourhood The instance first, then its neighbours, and how many neighbours it has in all.
     * @throws ApiError
     */
    public static getNeighbourhood(
        useCaseId: string,
        instanceId: string,
        limit?: number | null,
    ): CancelablePromise<InstanceService_Api_Dto_Neighbourhood> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/{instanceId}/neighbourhood',
            path: {
                'useCaseId': useCaseId,
                'instanceId': instanceId,
            },
            query: {
                'limit': limit,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Finds the instances whose name contains the text, case insensitive, or whose ID is the text, ordered by name.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param text The text the name contains, or the ID.
     * @param take The most instances returned, DefaultTake if not given.
     * @returns InstanceService_Api_Dto_Graph The instances found, without relations.
     * @throws ApiError
     */
    public static searchInstances(
        useCaseId: string,
        text?: string | null,
        take?: number | null,
    ): CancelablePromise<InstanceService_Api_Dto_Graph> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/graph/search',
            path: {
                'useCaseId': useCaseId,
            },
            query: {
                'text': text,
                'take': take,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets the given instances with every relation that touches them, at most 1000 IDs. Instances that do not exist or have no right in the use case are left out.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The IDs of the instances to read, provided in the request body.
     * @returns InstanceService_Api_Dto_Graph The part of the graph made of these instances, in the shape of the whole graph.
     * @throws ApiError
     */
    public static getGraphPart(
        useCaseId: string,
        requestBody: Array<string>,
    ): CancelablePromise<InstanceService_Api_Dto_Graph> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Instances/graph/part',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Gets where the nodes lie on a board of the use case: all of them, or those placed after the given sequence.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param board The board, such as hierarchy, bound from the route only.
     * @param since The sequence the caller holds: only places set after it are read. 0 or none for all.
     * @returns InstanceService_Api_Dto_BoardPositions The places as columns, the sequence of the board and whether the caller may place nodes.
     * @throws ApiError
     */
    public static getPositions(
        useCaseId: string,
        board: string,
        since?: number | null,
    ): CancelablePromise<InstanceService_Api_Dto_BoardPositions> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Instances/graph/positions/{board}',
            path: {
                'useCaseId': useCaseId,
                'board': board,
            },
            query: {
                'since': since,
            },
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                403: `The caller has no right in the use case.`,
            },
        });
    }
    /**
     * Saves where nodes lie on a board of the use case, the last save of a node winning. Move and Arrange replace places, Place sets only those of nodes without one.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param board The board, such as hierarchy, bound from the route only.
     * @param requestBody The places to save.
     * @returns InstanceService_Api_Dto_SavedPositions The sequence the save was given, none when nothing changed, and how many places were set.
     * @throws ApiError
     */
    public static savePositions(
        useCaseId: string,
        board: string,
        requestBody: InstanceService_Api_Dto_Request_SavePositions,
    ): CancelablePromise<InstanceService_Api_Dto_SavedPositions> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/{useCaseId}/Instances/graph/positions/{board}',
            path: {
                'useCaseId': useCaseId,
                'board': board,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                403: `The caller may write nothing in the use case.`,
            },
        });
    }
}
