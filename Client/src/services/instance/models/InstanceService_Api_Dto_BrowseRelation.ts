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
 * A relation followed from an element: the predicate and whether the element is its subject or object.
 */
export type InstanceService_Api_Dto_BrowseRelation = {
    /**
     * The ontology object property of the relation, as its full URI.
     */
    predicateUri?: string;
    /**
     * Whether the element is subject or object of the relation.
     */
    direction?: InstanceService_Domain_Models_Navigation_RelationDirection;
};

