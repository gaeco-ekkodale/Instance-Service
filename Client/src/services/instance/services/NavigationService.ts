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
import type { InstanceService_Api_Dto_BrowseQuery } from '../models/InstanceService_Api_Dto_BrowseQuery';
import type { InstanceService_Api_Dto_BrowseResult } from '../models/InstanceService_Api_Dto_BrowseResult';
import type { InstanceService_Api_Dto_ClassificationSchema } from '../models/InstanceService_Api_Dto_ClassificationSchema';
import type { InstanceService_Api_Dto_RelationCountResult } from '../models/InstanceService_Api_Dto_RelationCountResult';
import type { InstanceService_Api_Dto_Request_LockTargets } from '../models/InstanceService_Api_Dto_Request_LockTargets';
import type { InstanceService_Api_Services_LockState } from '../models/InstanceService_Api_Services_LockState';
import type { InstanceService_Api_Dto_ClassificationCount } from '../models/InstanceService_Api_Dto_ClassificationCount';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class NavigationService {
    /**
     * Lists the neighbours of an element or the elements of classifications.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody What to list.
     * @returns InstanceService_Api_Dto_BrowseResult One page of the list with the total and the requested value counts.
     * @throws ApiError
     */
    public static browse(
        useCaseId: string,
        requestBody: InstanceService_Api_Dto_BrowseQuery,
    ): CancelablePromise<InstanceService_Api_Dto_BrowseResult> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Navigation/browse',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Neither an element with a relation nor classifications are given, or a filter value is invalid.`,
                401: `Unauthorized`,
                404: `The use case does not hold the element.`,
            },
        });
    }
    /**
     * Counts the elements of each classification the caller may read.
     * @param useCaseId The id of the use case, bound from the route only.
     * @returns InstanceService_Api_Dto_ClassificationCount Per readable classification its name, guideline and the number of its active elements.
     * @throws ApiError
     */
    public static getClassificationCounts(
        useCaseId: string,
    ): CancelablePromise<Array<InstanceService_Api_Dto_ClassificationCount>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Navigation/classificationCounts',
            path: {
                'useCaseId': useCaseId,
            },
            errors: {
                401: `Unauthorized`,
            },
        });
    }
    /**
     * Takes or extends the caller's lock on elements no one else is editing.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The elements.
     * @returns InstanceService_Api_Services_LockState The lock of every element after the call; those of others are returned as they are.
     * @throws ApiError
     */
    public static acquireLocks(
        useCaseId: string,
        requestBody: InstanceService_Api_Dto_Request_LockTargets,
    ): CancelablePromise<Array<InstanceService_Api_Services_LockState>> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Navigation/locks',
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
     * Reads the active locks among elements.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The elements.
     * @returns InstanceService_Api_Services_LockState The active locks; elements without one are left out.
     * @throws ApiError
     */
    public static getLocks(
        useCaseId: string,
        requestBody: InstanceService_Api_Dto_Request_LockTargets,
    ): CancelablePromise<Array<InstanceService_Api_Services_LockState>> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Navigation/locks/query',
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
     * Releases the caller's locks; with force, an admin releases those of others too.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The elements.
     * @returns void
     * @throws ApiError
     */
    public static releaseLocks(
        useCaseId: string,
        requestBody: InstanceService_Api_Dto_Request_LockTargets,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Navigation/locks/release',
            path: {
                'useCaseId': useCaseId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `Unauthorized`,
                403: `Force was asked for by a caller who is not an admin.`,
            },
        });
    }
    /**
     * Counts the related elements of an element per relation, direction and classification.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param instanceId The id of the instance, bound from the route only.
     * @returns InstanceService_Api_Dto_RelationCountResult The counts, with the label of each relation.
     * @throws ApiError
     */
    public static getRelationCounts(
        useCaseId: string,
        instanceId: string,
    ): CancelablePromise<Array<InstanceService_Api_Dto_RelationCountResult>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/{useCaseId}/Navigation/{instanceId}/relationCounts',
            path: {
                'useCaseId': useCaseId,
                'instanceId': instanceId,
            },
            errors: {
                401: `Unauthorized`,
                404: `The use case does not hold the element.`,
            },
        });
    }
    /**
     * Describes classifications for the lists and editors of the navigation view.
     * @param useCaseId The id of the use case, bound from the route only.
     * @param requestBody The classifications to describe.
     * @returns InstanceService_Api_Dto_ClassificationSchema The schemas of the classifications the caller may read; the others are left out.
     * @throws ApiError
     */
    public static getSchemas(
        useCaseId: string,
        requestBody: Array<string>,
    ): CancelablePromise<Array<InstanceService_Api_Dto_ClassificationSchema>> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/{useCaseId}/Navigation/schemas',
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
}
