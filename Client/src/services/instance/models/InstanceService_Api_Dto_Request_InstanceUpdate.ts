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
/**
 * The update of one of several instances updated together.
 */
export type InstanceService_Api_Dto_Request_InstanceUpdate = {
    /**
     * The id of the instance.
     */
    id?: string | null;
    /**
     * The name of the node, or null to leave it.
     */
    name?: string | null;
    /**
     * The values that changed, and only those, keyed by property id or name.
     */
    properties?: Record<string, string> | null;
    /**
     * The version of the node the client loaded.
     */
    version?: number | null;
};

