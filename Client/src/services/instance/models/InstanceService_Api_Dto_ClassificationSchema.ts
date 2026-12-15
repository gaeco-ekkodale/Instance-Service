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
import type { InstanceService_Api_Dto_SchemaProperty } from './InstanceService_Api_Dto_SchemaProperty';
/**
 * The properties of a classification the caller may read, with what the caller may do.
 */
export type InstanceService_Api_Dto_ClassificationSchema = {
    /**
     * The classification.
     */
    classificationId?: string;
    /**
     * The name of the classification.
     */
    name?: string;
    /**
     * Whether the caller may create elements of the classification.
     */
    canCreate?: boolean;
    /**
     * Whether the caller may archive elements of the classification.
     */
    canDelete?: boolean;
    /**
     * The readable properties in guideline order.
     */
    properties?: Array<InstanceService_Api_Dto_SchemaProperty>;
};

