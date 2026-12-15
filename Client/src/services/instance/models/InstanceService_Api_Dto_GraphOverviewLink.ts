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
 * The relations of one predicate from the instances of one classification to those of another.
 */
export type InstanceService_Api_Dto_GraphOverviewLink = {
    /**
     * The classification of the subjects.
     */
    subjectClassificationId?: string;
    /**
     * The URI of the predicate.
     */
    predicateUri?: string;
    /**
     * The label of the predicate from the ontologies, if there is one.
     */
    label?: string | null;
    /**
     * The classification of the objects.
     */
    objectClassificationId?: string;
    /**
     * How many relations there are.
     */
    count?: number;
};

