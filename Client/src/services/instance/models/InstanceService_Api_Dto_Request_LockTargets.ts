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
 * The elements a lock request is about.
 */
export type InstanceService_Api_Dto_Request_LockTargets = {
    /**
     * The elements.
     */
    instanceIds?: Array<string>;
    /**
     * On release: also the locks of others; for admins only.
     */
    force?: boolean;
};

