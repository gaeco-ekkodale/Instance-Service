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
import type { InstanceService_Api_Dto_Request_CreateRelation } from './InstanceService_Api_Dto_Request_CreateRelation';
/**
 * The relations to remove and to create, saved together.
 */
export type InstanceService_Api_Dto_Request_RelationChanges = {
    /**
     * The relations to remove.
     */
    remove?: Array<InstanceService_Api_Dto_Request_CreateRelation>;
    /**
     * The relations to create.
     */
    create?: Array<InstanceService_Api_Dto_Request_CreateRelation>;
};

