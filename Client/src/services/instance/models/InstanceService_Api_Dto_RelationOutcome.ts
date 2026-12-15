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
import type { InstanceService_Api_Dto_RelationChangeKind } from './InstanceService_Api_Dto_RelationChangeKind';
import type { InstanceService_Api_Dto_RelationOutcomeStatus } from './InstanceService_Api_Dto_RelationOutcomeStatus';
import type { InstanceService_Api_Dto_RelationSkipReason } from './InstanceService_Api_Dto_RelationSkipReason';
/**
 * The result for one requested relation change.
 */
export type InstanceService_Api_Dto_RelationOutcome = {
    /**
     * Whether the relation was to be created or removed.
     */
    change?: InstanceService_Api_Dto_RelationChangeKind;
    /**
     * The subject of the relation.
     */
    subjectId?: string;
    /**
     * The ontology object property of the relation, as its full URI.
     */
    predicateUri?: string;
    /**
     * The object of the relation.
     */
    objectId?: string;
    /**
     * Whether the change was sent.
     */
    status?: InstanceService_Api_Dto_RelationOutcomeStatus;
    /**
     * Why the change was skipped, None when it was sent.
     */
    reason?: InstanceService_Api_Dto_RelationSkipReason;
};

