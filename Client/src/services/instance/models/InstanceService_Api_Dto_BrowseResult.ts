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
import type { InstanceService_Api_Dto_BrowseItem } from './InstanceService_Api_Dto_BrowseItem';
import type { InstanceService_Domain_Models_Navigation_ValueCount } from './InstanceService_Domain_Models_Navigation_ValueCount';
/**
 * One page of a list.
 */
export type InstanceService_Api_Dto_BrowseResult = {
    /**
     * The elements of the page.
     */
    items?: Array<InstanceService_Api_Dto_BrowseItem>;
    /**
     * The number of elements matching search and filters.
     */
    total?: number;
    /**
     * Per requested key, how often each value occurs.
     */
    valueCounts?: Record<string, Array<InstanceService_Domain_Models_Navigation_ValueCount>>;
};

