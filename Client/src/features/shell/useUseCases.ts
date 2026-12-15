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
import { UseCasesService } from '../../services/instance';
import { abortable } from '../../services/abortable';

/** The use cases the user can open: assigned to this app in PlatformConfig and with a right of the user's groups. */
export const useUseCases = () =>
	useQuery({
		queryKey: ['usecases'],
		queryFn: ({ signal }) => abortable(signal, UseCasesService.getUseCases()),
	});
