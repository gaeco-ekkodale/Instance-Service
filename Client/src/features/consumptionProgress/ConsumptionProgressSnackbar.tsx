// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { QueryClient, QueryKey, useQueryClient } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import { type InstanceService_Api_Dto_UseCase as UseCase } from '../../services/instance'
import { INSTANCE_QUERY_KEYS } from '../instances/useInstanceEdits'
import ProgressSnackbar from '../progress/ProgressSnackbar'
import { formatCount, type ProgressActivity, type ProgressKind } from '../progress/progressBoard'
import { ConsumptionProgress, useConsumptionProgress } from './useConsumptionProgress'

type Source = {
	kind: ProgressKind
	/** What is being done, with the name of the use case if known. */
	busy: (subjectName?: string | null) => string
	/** Shown for a while once it is through. */
	done: string
	/** Queries showing what the stream brings, refetched once it is through. */
	refetch: QueryKey[]
	/** True when applied counts what is done; otherwise it is a read position, and the snackbar counts from where the catch-up began. */
	counts?: boolean
	/** The name of the subject from the cached queries; guidelines and ontologies have none here. */
	subjectName?: (queryClient: QueryClient, subjectId: string) => string | null | undefined
}

const useCaseName = (queryClient: QueryClient, id: string) =>
	queryClient.getQueryData<UseCase[]>(['usecases'])?.find(useCase => useCase.id === id)?.name

/** The streams of the service's own progress hub, in the order of the snackbar. */
const SOURCES: Record<string, Source> = {
	graphOutbox: {
		kind: 'send',
		busy: () => 'Sending your changes',
		done: 'Changes sent',
		// The state topics bring them back once the event router applied them.
		refetch: [],
		counts: true,
	},
	guidelines: {
		kind: 'consume',
		busy: () => 'Reading guidelines',
		done: 'Guidelines read',
		// Classification names and properties come from the guidelines.
		refetch: [['classifications'], ['classification'], ['nodesMetaData'], ['nodeMetaData']],
	},
	ontologies: {
		kind: 'consume',
		busy: () => 'Reading ontologies',
		done: 'Ontologies read',
		// The possible relations and the relation labels of the graph come from the ontologies.
		refetch: [['possibleRelations'], ['nodesGraph'], ['filteredNodesGraph']],
	},
	accessRights: {
		kind: 'consume',
		busy: name => (name ? `Reading access rights of use case ${name}` : 'Reading access rights'),
		done: 'Access rights read',
		// The use cases listed are those the caller has rights in, so a new use case shows once its rights are here.
		refetch: [['usecases'], ['classifications'], ['classification'], ...INSTANCE_QUERY_KEYS.map(key => [key])],
		subjectName: useCaseName,
	},
	useCases: {
		kind: 'consume',
		busy: name => (name ? `Reading use case ${name}` : 'Reading use cases'),
		done: 'Use cases read',
		refetch: [['usecases']],
		subjectName: useCaseName,
	},
	graphChanges: {
		kind: 'consume',
		busy: name => (name ? `Reading instances of use case ${name}` : 'Reading instances'),
		done: 'Instances read',
		// The graph hub already refetches the instances of the open use case while they arrive.
		refetch: [],
		subjectName: useCaseName,
	},
}

const ORDER = Object.keys(SOURCES)

const count = (value: number) => formatCount(value, 'en-US')

/** True while a stream has something to do or cannot go on. */
const isBusy = (progress: ConsumptionProgress) =>
	progress.pending > 0 || Boolean(progress.rereading) || progress.retrying

const activityOf = (progress: ConsumptionProgress, config: Source, name?: string | null): ProgressActivity => {
	const total = progress.applied + progress.pending
	const counted = !config.counts
		? { left: progress.pending, position: progress.applied }
		: progress.pending > 0
			? { done: progress.applied, total }
			: {}
	const title = config.busy(name)
	if (progress.retrying)
		return {
			id: progress.source,
			kind: config.kind,
			title: `${title} is stuck`,
			// Only the outbox retries, and it counts.
			detail: `After ${count(progress.applied)} of ${count(total)}; the service keeps trying`,
			error: true,
			...counted,
		}
	return {
		id: progress.source,
		kind: config.kind,
		title: progress.rereading ? `${title} again from the start` : title,
		doneTitle: config.done,
		...counted,
	}
}

/**
 * Shows in a snackbar what the InstanceService works on, from its own progress hub: the guidelines,
 * ontologies, access rights, use cases and instances it reads, with what is left and rebuilds, and the
 * changes made here that it sends. Once a stream is through, the queries showing it are refetched,
 * so new classifications appear without a reload.
 */
const ConsumptionProgressSnackbar = () => {
	const queryClient = useQueryClient()
	const [activities, setActivities] = useState<ProgressActivity[]>([])
	const seen = useRef(new Map<string, ConsumptionProgress>())

	const refetch = (config: Source) => {
		for (const queryKey of config.refetch) queryClient.invalidateQueries({ queryKey })
	}

	useConsumptionProgress(`${import.meta.env.VITE_INSTANCE_SERVER_URL}/hubs/progress`, streams => {
		const next: ProgressActivity[] = []
		for (const progress of [...streams].sort((a, b) => ORDER.indexOf(a.source) - ORDER.indexOf(b.source))) {
			const config = SOURCES[progress.source]
			if (!config) continue
			const previous = seen.current.get(progress.source)
			seen.current.set(progress.source, progress)

			if (isBusy(progress)) {
				const name =
					progress.subjectId && config.subjectName
						? config.subjectName(queryClient, progress.subjectId)
						: null
				next.push(activityOf(progress, config, name))
				continue
			}

			// Through. A small batch between two messages shows only in a changed applied (a count or
			// a read position); on connecting there is nothing to compare with.
			if (
				previous &&
				(isBusy(previous) ||
					previous.applied !== progress.applied ||
					previous.subjectId !== progress.subjectId)
			)
				refetch(config)
		}
		setActivities(next)
	})

	return <ProgressSnackbar activities={activities} locale='en-US' />
}

export default ConsumptionProgressSnackbar
