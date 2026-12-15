// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQuery } from '@tanstack/react-query';
import { ApiError, InstancesService } from '../services/instance';
import { abortable } from '../services/abortable';

/** The most neighbours read, as many as the server returns at most. */
export const NEIGHBOURHOOD_LIMIT = 2000;

/**
 * An instance with its access, its direct neighbours and the relations between them, without
 * reading the whole graph.
 */
export const useGetNeighbourhood = (useCaseId?: string | null, instanceId?: string | null) =>
	useQuery({
		queryKey: ['instanceNeighbourhood', useCaseId, instanceId],
		queryFn: ({ signal }) => abortable(signal, InstancesService.getNeighbourhood(useCaseId!, instanceId!, NEIGHBOURHOOD_LIMIT)),
		enabled: !!useCaseId && !!instanceId,
		// Not part of the use case: asking again does not change that.
		retry: (failures, error) => !(error instanceof ApiError && error.status === 404) && failures < 3,
	});
