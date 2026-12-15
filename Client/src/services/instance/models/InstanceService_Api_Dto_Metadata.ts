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
import type { InstanceService_Api_Dto_MetadataProperty } from './InstanceService_Api_Dto_MetadataProperty';
export type InstanceService_Api_Dto_Metadata = {
    /**
     * The id of the node.
     */
    id?: string | null;
    /**
     * The name of the node.
     */
    name?: string | null;
    /**
     * The id of the classification of the node.
     */
    classificationId?: string | null;
    /**
     * The name of the classification of the node.
     */
    classificationName?: string | null;
    /**
     * The properties of the node.
     */
    properties?: Array<InstanceService_Api_Dto_MetadataProperty> | null;
    /**
     * The version of the node. An edit sends the version it was based on.
     */
    version?: number;
    /**
     * active or archived.
     */
    status?: string | null;
    /**
     * When the node was archived, while it is.
     */
    archivedAt?: string | null;
    /**
     * The source that archived it, while it is archived.
     */
    archivedBy?: string | null;
};

