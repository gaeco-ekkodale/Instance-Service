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
import type { InstanceService_Domain_Models_Navigation_RelationDirection } from './InstanceService_Domain_Models_Navigation_RelationDirection';
/**
 * The number of related elements per relation of an element, with the label of the relation.
 */
export type InstanceService_Api_Dto_RelationCountResult = {
    /**
     * The ontology object property of the relation, as its full URI.
     */
    predicateUri?: string;
    /**
     * Whether the element is subject or object of the relation.
     */
    direction?: InstanceService_Domain_Models_Navigation_RelationDirection;
    /**
     * The classification of the elements at the other end.
     */
    classificationId?: string;
    /**
     * The number of such elements the caller may read.
     */
    count?: number;
    /**
     * The human-readable label of the relation, empty when the ontology has none.
     */
    label?: string;
};

