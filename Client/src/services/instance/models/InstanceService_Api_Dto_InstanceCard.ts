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
import type { InstanceService_Api_Dto_InstanceCardValue } from './InstanceService_Api_Dto_InstanceCardValue';
/**
 * What the card of an instance shows besides its name and class: a few of its values and how much
 * of it is filled in, as far as the caller may read it.
 */
export type InstanceService_Api_Dto_InstanceCard = {
    /**
     * The id of the instance.
     */
    id?: string | null;
    /**
     * The properties the caller may read that hold a value.
     */
    filled?: number;
    /**
     * The properties the caller may read.
     */
    total?: number;
    /**
     * At most InstanceService.Api.Mapping.InstanceCardMapper.MaxValues values to show, in the order of the classification.
     */
    values?: Array<InstanceService_Api_Dto_InstanceCardValue> | null;
};

