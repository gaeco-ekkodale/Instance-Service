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
/**
 * The instance a create request made.
 */
/**
 * The answer to an edit: 202 once it is recorded, 200 without event ids when it changed nothing.
 * The outcome follows on the graph hub under the event ids.
 */
export type InstanceService_Api_Dto_GraphWriteResponse = {
    /**
     * The instance the edit created, for a create.
     */
    id?: string | null;
    /**
     * The event id of the first change of the edit (the node for a create).
     */
    eventId?: string | null;
    /**
     * The event ids of every change of the edit, in order; empty when nothing changed.
     */
    eventIds?: Array<string> | null;
    /**
     * For a delete: by instance ID, the effective sources other than this service that set its values,
     * e.g. app-excel-importer/Rooms.xlsx. Such a source likely still knows the instance, which then stays
     * after the delete. Only instances with such sources are listed; left out when none.
     */
    otherSources?: Record<string, Array<string>> | null;
};
