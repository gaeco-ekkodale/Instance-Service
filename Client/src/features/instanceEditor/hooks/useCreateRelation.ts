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
import { InstanceService_Api_Dto_Request_CreateRelation as CreateRelation } from '../../../services/instance';
import { createRelationTracked } from '../../graphWrites/trackedWrites';

/** Marks the creates in the mutation cache, where the graph finds them to show them before the server has them. */
export const createRelationKey = (useCaseId?: string | null) => ['createRelation', useCaseId] as const;

/** Stops showing a relation from its create, as when it is removed again or its create is handled. */
export const forgetRelationCreate = (queryClient: QueryClient, useCaseId: string | null | undefined, relation: CreateRelation) => {
	const cache = queryClient.getMutationCache();
	cache
		.findAll({ mutationKey: createRelationKey(useCaseId) })
		.filter(mutation => {
			const variables = mutation.state.variables as CreateRelation | undefined;
			return (
				!!variables &&
				variables.subjectId === relation.subjectId &&
				variables.objectId === relation.objectId &&
				variables.predicateUri === relation.predicateUri
			);
		})
		.forEach(mutation => cache.remove(mutation));
};

/**
 * Hook to create a single relation between two instances. The relation is shown at once from this
 * mutation (see optimisticCreates) until its create is handled.
 * @param useCaseId - The use case ID
 * @returns Mutation for creating one relation
 */
export const useCreateRelation = (useCaseId?: string | null) => {
	const queryClient = useQueryClient();

	return useMutation({
		mutationKey: createRelationKey(useCaseId),
		mutationFn: (relation: CreateRelation) =>
			createRelationTracked(useCaseId!, relation, {
				onSettled: () => forgetRelationCreate(queryClient, useCaseId!, relation),
			}),
		onError: () => {
			notify({ severity: 'error', title: 'Error creating relation' });
		},
		onSuccess: () => {
			notify({ severity: 'info', title: 'Connection saved, being applied' });
		},
	});
};
