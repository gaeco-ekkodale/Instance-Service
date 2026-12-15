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
 * The lock state of one element as a caller sees it.
 */
export type InstanceService_Api_Services_LockState = {
    /**
     * The element.
     */
    instanceId?: string;
    /**
     * The name of the user holding the lock.
     */
    userName?: string;
    /**
     * Whether the caller holds the lock.
     */
    isOwn?: boolean;
    /**
     * When the lock ends unless its holder changes the element again.
     */
    expiresAt?: string;
};

