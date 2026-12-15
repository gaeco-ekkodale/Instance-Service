// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { CancelablePromise } from './instance'

/**
 * Ties a request of the generated client to the signal React Query hands to a query function. A
 * query nobody needs any more - its view left, its use case switched - then aborts its HTTP request,
 * and the server stops reading instead of answering into the void.
 *
 * @param signal - The signal of the query function.
 * @param request - The request of the generated client.
 * @returns The request.
 */
export const abortable = <T>(signal: AbortSignal, request: CancelablePromise<T>): CancelablePromise<T> => {
	if (signal.aborted) request.cancel()
	else signal.addEventListener('abort', () => request.cancel(), { once: true })

	return request
}
