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
 * A classification the caller may read, with the number of its active elements: an entry of the start page.
 */
export type InstanceService_Api_Dto_ClassificationCount = {
    /**
     * The classification.
     */
    classificationId?: string;
    /**
     * The name of the classification; its identifier when the guideline does not know it.
     */
    name?: string;
    /**
     * The name of the guideline the classification belongs to, empty when unknown.
     */
    guidelineName?: string;
    /**
     * The number of active elements of the classification in the use case.
     */
    count?: number;
};

