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
import type { InstanceService_Domain_Models_Navigation_PropertyFilter } from './InstanceService_Domain_Models_Navigation_PropertyFilter';
import type { InstanceService_Domain_Models_Navigation_SortKey } from './InstanceService_Domain_Models_Navigation_SortKey';
/**
 * A list request of the navigation view: the neighbours of an element along one or more relations,
 * or every element of some classifications.
 */
export type InstanceService_Api_Dto_BrowseQuery = {
    /**
     * The element whose neighbours are listed; null to list whole classifications.
     */
    instanceId?: string | null;
    /**
     * The relations followed from InstanceId; the neighbours along any of them are listed.
     */
    relations?: Array<InstanceService_Api_Dto_BrowseRelation>;
    /**
     * The classifications to list, or to narrow a list of neighbours down to. Empty: every
     * classification the caller may read.
     */
    classificationIds?: Array<string>;
    /**
     * The elements the list is narrowed to, e.g. those of a filtered graph; null for no narrowing.
     */
    instanceIds?: Array<string> | null;
    /**
     * Text the name or a readable value has to contain.
     */
    search?: string | null;
    /**
     * All of these have to hold; a filter on name applies to the name.
     */
    filters?: Array<InstanceService_Domain_Models_Navigation_PropertyFilter>;
    /**
     * The sort keys, the first one first.
     */
    sort?: Array<InstanceService_Domain_Models_Navigation_SortKey>;
    /**
     * How many elements are skipped.
     */
    skip?: number;
    /**
     * How many elements are returned at most (up to 1000).
     */
    take?: number;
    /**
     * The keys to count the values of: classification or property identifiers.
     */
    countValuesOf?: Array<string>;
};

