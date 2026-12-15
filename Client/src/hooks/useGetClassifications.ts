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
import { ClassificationsService } from '../services/instance';
import { abortable } from '../services/abortable';

/**
 * Hook to fetch all classifications for a given use case.
 * @param useCaseId - The use case ID
 * @returns Query result containing the list of classifications
 */
export const useGetClassifications = (useCaseId?: string | null) => {
	return useQuery({
		queryKey: ['classifications', useCaseId],
		queryFn: ({ signal }) => abortable(signal, ClassificationsService.getClassificationsByUseCaseUserGroup(useCaseId!)),
		enabled: !!useCaseId,
	});
};
