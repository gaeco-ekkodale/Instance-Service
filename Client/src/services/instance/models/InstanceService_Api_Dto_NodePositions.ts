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
 * Places of nodes on a board, as columns: the nth node is at (X[n], Y[n]).
 */
export type InstanceService_Api_Dto_NodePositions = {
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
     * Indexes into Ids of the nodes a person put where they are.
     */
    byHand?: Array<number> | null;
};
