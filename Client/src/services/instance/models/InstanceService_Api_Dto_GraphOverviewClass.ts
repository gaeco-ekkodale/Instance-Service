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
import type { InstanceService_Domain_Models_Enums_Accessibility } from './InstanceService_Domain_Models_Enums_Accessibility';
/**
 * A classification of a graph overview.
 */
export type InstanceService_Api_Dto_GraphOverviewClass = {
    /**
     * The id of the classification.
     */
    classificationId?: string;
    /**
     * The name of the classification.
     */
    classificationName?: string;
    /**
     * The name of the guideline that defines the classification.
     */
    guidelineName?: string;
    /**
     * The accessibility the rights of the use case give on the classification.
     */
    accessibility?: InstanceService_Domain_Models_Enums_Accessibility;
    /**
     * How many instances it has.
     */
    instanceCount?: number;
};

