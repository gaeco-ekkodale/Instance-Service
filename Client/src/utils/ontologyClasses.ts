// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** The classes every class belongs to, as for the Event Router. */
const EVERYTHING = new Set(['http://www.w3.org/2002/07/owl#Thing', 'http://www.w3.org/2000/01/rdf-schema#Resource'])

/** Whether a domain or range of the ontology takes every class. */
export const takesAnyClass = (end?: string | null) => !!end && EVERYTHING.has(end)

/** Whether a domain or range of the ontology takes an instance of the class. */
export const endTakes = (end: string | null | undefined, classificationId: string | null | undefined) =>
	!!end && !!classificationId && (end === classificationId || EVERYTHING.has(end))
