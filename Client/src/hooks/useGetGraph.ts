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
import { InstanceService_Api_Dto_Graph as Graph, InstancesService } from '../services/instance';
import { abortable } from '../services/abortable';
import { shareGraph } from '../features/instances/graphChanges';

/**
 * Hook to fetch the graph data for a given use case.
 * @param useCaseId - The use case ID
 * @param enabled - Whether the graph is read; while not, a graph read before is still returned
 * @returns Query result containing the graph data
 */
export const useGetGraph = (useCaseId?: string | null, enabled = true) => {
	return useQuery({
		queryKey: ['nodesGraph', useCaseId],
		queryFn: ({ signal }) => abortable(signal, InstancesService.getGraph(useCaseId!)),
		enabled: !!useCaseId && enabled,
		// By ID: a graph read again in full keeps what did not change (see shareGraph).
		structuralSharing: (held, read) => shareGraph(held as Graph | undefined, read as Graph),
	});
};
