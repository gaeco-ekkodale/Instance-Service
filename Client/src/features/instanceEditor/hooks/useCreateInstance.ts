// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { QueryClient, useMutation, useQueryClient } from '@tanstack/react-query';
import { notify } from '../../progress/progressBoard';
import { InstanceService_Api_Dto_Request_CreateInstance as CreateInstance, InstancesService } from '../../../services/instance';
import { graphWrites } from '../../graphWrites/graphWrites';

/** Marks the creates in the mutation cache, where the graph finds them to show them before the server has them. */
export const createInstanceKey = (useCaseId?: string | null) => ['createInstance', useCaseId] as const;

/**
 * Stops showing an instance from its create. Done once the create is handled: by then the graph from
 * the server holds the instance, or the event router did not apply it.
 */
const forgetInstanceCreate = (queryClient: QueryClient, useCaseId: string | null | undefined, instanceId: string) => {
	const cache = queryClient.getMutationCache();
	cache
		.findAll({ mutationKey: createInstanceKey(useCaseId) })
		.filter(mutation => mutation.state.data === instanceId)
		.forEach(mutation => cache.remove(mutation));
};

/**
 * Hook to create a new instance/node.
 *
 * The server records the create and answers at once with the id of the new instance; the event
 * router applies it, and the instance arrives with the change notification. Until then the graph
 * shows it from this mutation (see optimisticCreates), until the create is handled.
 *
 * @param useCaseId - The use case ID
 * @returns Mutation for creating an instance, resolving to the id of the new instance
 */
export const useCreateInstance = (useCaseId?: string | null) => {
	const queryClient = useQueryClient();

	return useMutation({
		mutationKey: createInstanceKey(useCaseId),
		mutationFn: (newNode: CreateInstance) => {
			if (newNode.properties) {
				newNode.properties = Object.entries(newNode.properties).reduce((acc, [key, value]) => {
					acc[key] = String(value);
					return acc;
				}, {} as Record<string, string>);
			}
			return InstancesService.createInstance(useCaseId!, newNode).then(created => {
				const id = created.id;
				if (id)
					graphWrites.track(created, {
						instanceIds: [id],
						onSettled: () => forgetInstanceCreate(queryClient, useCaseId, id),
					});
				return id;
			});
		},
		onError: () => {
			notify({ severity: 'error', title: 'Error creating new node' });
		},
		onSuccess: () => {
			notify({ severity: 'info', title: 'Node saved, being applied' });
		},
	});
};
