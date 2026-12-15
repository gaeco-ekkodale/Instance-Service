// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMutation } from '@tanstack/react-query';
import { notify } from '../../progress/progressBoard';
import { InstanceService_Api_Dto_Request_CreateRelation as CreateRelation, RelationsService } from '../../../services/instance';
import { graphWrites } from '../../graphWrites/graphWrites';

/**
 * Hook to create relations between instances. The server records them and answers at once; they
 * arrive with the change notification once the event router applied them.
 * @param useCaseId - The use case ID
 * @returns Mutation for creating relations
 */
export const useCreateRelations = (useCaseId?: string | null) =>
	useMutation({
		mutationFn: (relations: CreateRelation[]) =>
			RelationsService.createRelations(useCaseId!, relations).then(response => {
				graphWrites.track(response, { instanceIds: [...new Set(relations.map(relation => relation.subjectId))] });
				return response;
			}),
		onError: () => {
			notify({ severity: 'error', title: 'Error creating relation' });
		},
		onSuccess: () => {
			notify({ severity: 'info', title: 'Connection saved, being applied' });
		},
	});
