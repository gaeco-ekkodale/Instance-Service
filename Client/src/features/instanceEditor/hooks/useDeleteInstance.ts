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
import { apiErrorMessage } from '../../../utils/apiErrorMessage';
import { deleteInstanceTracked } from '../../graphWrites/trackedWrites';

/**
 * Hook to delete an instance/node (NodeDeleted). The event router deletes it for good once no
 * source knows it any more; while another source, e.g. an import, still delivers it, it stays and a
 * hint says so (see deleteInstanceTracked). The instance leaves the views with the change notification.
 * @param nodeId - The node ID to delete
 * @param useCaseId - The use case ID
 * @returns Mutation
 */
export const useDeleteInstance = (nodeId?: string | null, useCaseId?: string | null) =>
	useMutation({
		mutationFn: () => deleteInstanceTracked(useCaseId!, nodeId!),
		onError: (error) => {
			notify({ severity: 'error', title: apiErrorMessage(error, 'The instance could not be deleted') });
		},
	});
