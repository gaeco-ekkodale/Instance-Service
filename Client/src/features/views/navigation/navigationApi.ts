// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { keepPreviousData, useQueries, useQuery } from '@tanstack/react-query'
import { useMemo } from 'react'
import {
	NavigationService,
	type InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
	type InstanceService_Api_Dto_ClassificationSchema as ClassificationSchema,
} from '../../../services/instance'

/** The number of elements per readable classification, for the start page. */
export const useClassificationCounts = (useCaseId: string | null) =>
	useQuery({
		queryKey: ['navClassificationCounts', useCaseId],
		queryFn: () => NavigationService.getClassificationCounts(useCaseId!),
		enabled: !!useCaseId,
	})

/** The related elements of an element per relation, direction and classification. */
export const useRelationCounts = (useCaseId: string | null, instanceId: string | null) =>
	useQuery({
		queryKey: ['navRelationCounts', useCaseId, instanceId],
		queryFn: () => NavigationService.getRelationCounts(useCaseId!, instanceId!),
		enabled: !!useCaseId && !!instanceId,
	})

/** One page of a list; the previous page stays visible while the next one loads. */
export const useBrowse = (useCaseId: string | null, query: BrowseQuery | null) =>
	useQuery({
		queryKey: ['navBrowse', useCaseId, query],
		queryFn: () => NavigationService.browse(useCaseId!, query!),
		enabled: !!useCaseId && !!query,
		placeholderData: keepPreviousData,
	})

/**
 * The schemas of classifications, each fetched once and cached on its own, so a mixed list asks
 * only for the classifications it has not seen yet.
 */
export const useSchemas = (useCaseId: string | null, classificationIds: string[]): Map<string, ClassificationSchema> => {
	const ids = useMemo(() => [...new Set(classificationIds.filter(Boolean))].sort(), [classificationIds])
	const results = useQueries({
		queries: ids.map(id => ({
			queryKey: ['navSchema', useCaseId, id],
			queryFn: async () => (await NavigationService.getSchemas(useCaseId!, [id]))[0] ?? null,
			enabled: !!useCaseId,
			staleTime: 5 * 60_000,
		})),
	})

	const key = results.map(result => result.dataUpdatedAt).join(',')
	return useMemo(() => {
		const schemas = new Map<string, ClassificationSchema>()
		results.forEach(result => {
			if (result.data?.classificationId) schemas.set(result.data.classificationId, result.data)
		})
		return schemas
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [key])
}
