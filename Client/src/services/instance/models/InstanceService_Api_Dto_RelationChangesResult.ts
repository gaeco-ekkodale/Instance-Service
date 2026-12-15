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
import type { InstanceService_Api_Dto_RelationOutcome } from './InstanceService_Api_Dto_RelationOutcome';
/**
 * The answer to relation changes saved together: one outcome per requested relation and, when
 * any was sent, the batch the graph hub names once the event router handled it.
 */
export type InstanceService_Api_Dto_RelationChangesResult = {
    /**
     * The instance the edit created, for a create.
     */
    id?: string | null;
    /**
     * What the graph hub names as the cause of the edit's changes (CausedBy): the event id of a
     * single change, the batch id of an edit with several changes.
     */
    eventId?: string | null;
    /**
     * The same as EventId as a list; empty when nothing changed.
     */
    eventIds?: Array<string>;
    /**
     * One outcome per requested relation: removals first, then creations, each in request order.
     */
    relations?: Array<InstanceService_Api_Dto_RelationOutcome>;
};

