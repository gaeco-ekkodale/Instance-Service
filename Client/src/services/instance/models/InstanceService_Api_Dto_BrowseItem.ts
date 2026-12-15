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
import type { InstanceService_Api_Dto_BrowseRelation } from './InstanceService_Api_Dto_BrowseRelation';
/**
 * One element of a list, with the values the caller may read.
 */
export type InstanceService_Api_Dto_BrowseItem = {
    /**
     * The id of the element.
     */
    id?: string;
    /**
     * The name of the element.
     */
    name?: string;
    /**
     * The classification of the element.
     */
    classificationId?: string;
    /**
     * The version of the element; an edit sends the version it was based on.
     */
    version?: number;
    /**
     * The recorded values the caller may read, by property identifier.
     */
    properties?: Record<string, string>;
    /**
     * For neighbours: the requested relations that connect the element to the listed one.
     */
    via?: Array<InstanceService_Api_Dto_BrowseRelation>;
};

