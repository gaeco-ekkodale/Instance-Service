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
import type { InstanceService_Domain_Models_Enums_Placement } from './InstanceService_Domain_Models_Enums_Placement';
/**
 * Places of nodes saved together: one move, or everything laid out anew.
 */
export type InstanceService_Api_Dto_Request_SavePositions = {
    placement?: InstanceService_Domain_Models_Enums_Placement;
    /**
     * The nodes.
     */
    ids?: Array<string> | null;
    /**
     * Where each lies across, in graph units.
     */
    x?: Array<number> | null;
    /**
     * Where each lies down, in graph units.
     */
    y?: Array<number> | null;
    /**
     * Chosen by the client, handed back with the announcement so that it can tell its own saves.
     */
    sender?: string | null;
};
