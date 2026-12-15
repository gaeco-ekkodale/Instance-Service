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
import type { InstanceService_Api_Dto_Instance } from './InstanceService_Api_Dto_Instance';
import type { InstanceService_Api_Dto_InstanceRelation } from './InstanceService_Api_Dto_InstanceRelation';
/**
 * An instance with its direct neighbours and the relations between it and them.
 */
export type InstanceService_Api_Dto_Neighbourhood = {
    /**
     * The instance first, then its neighbours, at most as many as were asked for.
     */
    instances?: Array<InstanceService_Api_Dto_Instance>;
    /**
     * The relations between the instance and the neighbours returned.
     */
    relations?: Array<InstanceService_Api_Dto_InstanceRelation>;
    /**
     * How many neighbours the instance has, including those left out.
     */
    neighbourCount?: number;
};

