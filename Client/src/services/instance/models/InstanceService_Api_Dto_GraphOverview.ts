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
import type { InstanceService_Api_Dto_GraphOverviewClass } from './InstanceService_Api_Dto_GraphOverviewClass';
import type { InstanceService_Api_Dto_GraphOverviewLink } from './InstanceService_Api_Dto_GraphOverviewLink';
/**
 * What a large graph is entered by: its classifications with their number of instances, and the
 * relations between them counted per predicate. Small enough to draw whatever the graph's size.
 */
export type InstanceService_Api_Dto_GraphOverview = {
    /**
     * How many instances the graph has.
     */
    instanceCount?: number;
    /**
     * How many relations lead between its instances.
     */
    relationCount?: number;
    /**
     * The classifications with instances, the largest first.
     */
    classes?: Array<InstanceService_Api_Dto_GraphOverviewClass>;
    /**
     * The relations between the classifications, the most frequent first.
     */
    links?: Array<InstanceService_Api_Dto_GraphOverviewLink>;
};

