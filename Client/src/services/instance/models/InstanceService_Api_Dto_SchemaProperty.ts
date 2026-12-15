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
import type { Guideline_Model_Enums_StorageType } from './Guideline_Model_Enums_StorageType';
import type { InstanceService_Api_Dto_MetadataPropertyEnumValue } from './InstanceService_Api_Dto_MetadataPropertyEnumValue';
/**
 * A property of a classification as the navigation view shows it: in columns, filters and editors.
 */
export type InstanceService_Api_Dto_SchemaProperty = {
    /**
     * The identifier of the guideline property; values are keyed by it.
     */
    id?: string;
    /**
     * The name of the property.
     */
    name?: string;
    /**
     * The property set the property belongs to, for grouping.
     */
    propertySetName?: string;
    /**
     * How values are stored, which decides editor and filter.
     */
    storageType?: Guideline_Model_Enums_StorageType;
    /**
     * The kind of guideline property, e.g. PropertyEnum for a value list.
     */
    propertyType?: string;
    /**
     * The values of a value list.
     */
    enumValues?: Array<InstanceService_Api_Dto_MetadataPropertyEnumValue>;
    /**
     * The lower bound of a number.
     */
    min?: string | null;
    /**
     * The upper bound of a number.
     */
    max?: string | null;
    /**
     * Whether the guideline requires a value.
     */
    isRequired?: boolean;
    /**
     * Whether the caller may write the property.
     */
    isWritable?: boolean;
};

