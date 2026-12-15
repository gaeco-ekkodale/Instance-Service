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
import type { InstanceService_Api_Dto_UseCase } from '../models/InstanceService_Api_Dto_UseCase';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class UseCasesService {
    /**
     * Retrieve the use cases of the caller.
     * The use cases in which the user groups of the caller have any right, ordered by name.
     * @returns InstanceService_Api_Dto_UseCase OK
     * @throws ApiError
     */
    public static getUseCases(): CancelablePromise<Array<InstanceService_Api_Dto_UseCase>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/UseCases',
            errors: {
                401: `Unauthorized`,
            },
        });
    }
}
