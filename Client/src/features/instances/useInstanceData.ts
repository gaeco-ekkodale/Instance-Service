// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState, useEffect, useLayoutEffect, useMemo, useCallback, useRef } from 'react'
import { useNavigate } from 'react-router-dom'
import { notify } from '../progress/progressBoard'
import { useGraphSearchParams, useGetGraph, useGetFilteredGraph } from '../../hooks'
import { Route } from '../../routes/instancesRoute'
import { useHost } from '../host/hostContext'
import type { SelectOptions } from '../host/pluginProps'

/** The views of the instances. */
export type InstanceView = 'graph' | 'table' | 'navigation'

/**
 * The instances of the current use case, the filters they are shown under and the view state
 * both views share. Published by InstancesProvider; the result keeps its identity while
 * nothing in it changed, so consumers of the context only re-render on a real change.
 */
export const useInstanceData = () => {
	// URL search params
	const { useCaseId, nodeId: urlNodeId, searchTerm, classificationId, textQuery } = useGraphSearchParams()
	const navigate = useNavigate()

	// The instance the module wrote to the URL counts at once. The router updates the URL in a
	// transition, after the state that went with the write: read from the URL alone, a view would see
	// the previous instance in between, select it and report it, taking the selection back. `passed`
	// are the instances the URL may still show on its way: the one before the first write and those of
	// the writes since (quick steps, e.g. arrow keys through a list). Dropped once the URL shows the
	// last write, or moves elsewhere (browser back, a link).
	const [written, setWritten] = useState<{ nodeId: string | null; passed: (string | null)[] } | null>(null)
	if (written && (urlNodeId === written.nodeId || !written.passed.includes(urlNodeId))) setWritten(null)
	const nodeId = written && written.passed.includes(urlNodeId) ? written.nodeId : urlNodeId

	// Local state
	const [view, setView] = useState<InstanceView>('navigation')
	const isNodeView = view === 'graph'

	// The selection shared with the host: what a view selected is reported, and a selection made
	// elsewhere (a viewer, a link) is asked for here as hostRequest, which the view shown follows.
	const host = useHost()
	const [reported, setReported] = useState<string | null>(null)
	const [hostRequest, setHostRequest] = useState<string | null>(null)
	const incoming = host.selection?.nodeId ?? null
	const incomingUseCase = host.selection?.useCaseId
	const [seenIncoming, setSeenIncoming] = useState<string | null>(incoming)
	if (incoming !== seenIncoming) {
		setSeenIncoming(incoming)
		if (incoming && incoming !== reported && (!incomingUseCase || incomingUseCase === useCaseId)) setHostRequest(incoming)
	}

	const { select } = host
	// Read when a view reports, so reportSelection keeps its identity: views report from effects that
	// depend on it, and a new identity with every host selection would report their old selection again.
	// `writing`: the URL the module wrote is not shown yet (see `written`).
	const latest = useRef({ select, incoming, reported, hostRequest, useCaseId, writing: written !== null })
	useLayoutEffect(() => {
		latest.current = { select, incoming, reported, hostRequest, useCaseId, writing: written !== null }
	})

	// The host writes its selection into the URL from the location it knows. Told while the module's
	// own URL is still on its way, it would write the previous instance back into the URL, and the view
	// would follow it there: to the element the user just came from. So the host learns the selection
	// once the URL shows the module's step.
	const deferredSelect = useRef<Parameters<typeof select> | null>(null)
	useEffect(() => {
		if (written || !deferredSelect.current) return
		const args = deferredSelect.current
		deferredSelect.current = null
		latest.current.select(...args)
	})
	/**
	 * Reports the instance a view selected to the host, so its viewers show it. With options (a viewer
	 * to open) it is reported also when unchanged.
	 */
	const reportSelection = useCallback((instanceId: string | null, classificationId?: string | null, options?: SelectOptions) => {
		const current = latest.current
		// Unchanged since the last report: reporting it would take back a selection made elsewhere (a pick in a viewer).
		if (instanceId === current.reported && !options) return
		// Nothing selected yet, or a request of the host still to be shown: nothing to clear.
		if (!instanceId && (!current.reported || current.hostRequest)) return
		latest.current = { ...current, reported: instanceId, hostRequest: null }
		setReported(instanceId)
		setHostRequest(null)
		if (instanceId === current.incoming && !options) {
			deferredSelect.current = null
			return
		}
		const args: Parameters<typeof current.select> = [
			instanceId && current.useCaseId
				? { nodeId: instanceId, classification: classificationId ?? undefined, useCaseId: current.useCaseId }
				: null,
			options,
		]
		if (current.writing) deferredSelect.current = args
		else current.select(...args)
	}, [])
	const clearHostRequest = useCallback(() => setHostRequest(null), [])
	/** The instance selected in the module, as the host knows it. */
	const selectedInstanceId = incoming ?? reported

	// Queries. Under a filter, graph and table show the filtered graph only; the whole graph is read
	// for the navigation view, which walks it.
	const { data: graph, isLoading: graphIsLoading } = useGetGraph(useCaseId, !textQuery || view === 'navigation')


	const {
		data: filteredGraph,
		isLoading: filteredGraphIsLoading,
		isSuccess: filteredGraphSuccess,
		isError: filteredGraphError,
	} = useGetFilteredGraph(useCaseId, textQuery)

	// Notices for the filtered graph
	useEffect(() => {
		if (textQuery && filteredGraphSuccess) {
			notify({ severity: 'success', title: 'Fetched filtered graph successfully' })
		} else if (textQuery && filteredGraphError) {
			notify({ severity: 'error', title: 'Error fetching filtered graph' })
		}
	}, [filteredGraphSuccess, filteredGraphError, textQuery])

	// Derived data
	const instanceData = useMemo(() => {
		return filteredGraph?.instances ?? graph?.instances ?? []
	}, [graph, filteredGraph])

	const instanceDataProperties = useMemo(
		() => instanceData.filter(instance => instance.classificationId === classificationId),
		[instanceData, classificationId],
	)

	const pendingStep = useRef<{ search: string; replace: boolean } | null>(null)
	/**
	 * Writes the instance to the URL; it counts as `nodeId` at once (see `written`). `replace` takes the
	 * place of the current history entry, for a step the browser's back button should pass over.
	 */
	const writeNode = useCallback(
		(instanceId: string | null, keepClassification: boolean, replace = false) => {
			if (!useCaseId) return

			const params = new URLSearchParams({ useCaseId })
			if (instanceId) params.set('nodeId', instanceId)
			if (textQuery) params.set('textQuery', textQuery)
			if (keepClassification && classificationId) params.set('classificationId', classificationId)

			setWritten(current => ({ nodeId: instanceId, passed: current ? [...current.passed, current.nodeId] : [urlNodeId] }))
			// Known at once to reportSelection, which a view may call in the same pass.
			latest.current = { ...latest.current, writing: true }
			// Navigated once the effects of the pass have run. A selection made in a viewer changes the
			// host and the module in one pass; the host's effect, which runs after the module's, writes
			// the host's selection into the URL it knows, without the module's step, and would take it back.
			const step = pendingStep.current
			pendingStep.current = { search: `?${params.toString()}`, replace: step ? step.replace && replace : replace }
			if (step) return
			setTimeout(() => {
				const next = pendingStep.current
				pendingStep.current = null
				if (next) navigate({ pathname: Route.path, search: next.search }, { replace: next.replace })
			})
		},
		[useCaseId, textQuery, classificationId, urlNodeId, navigate],
	)

	// Navigation helper. Keeps the filters of both views, so opening an instance from the
	// table does not drop its classification.
	const navigateToNode = useCallback(
		(instanceId?: string, options?: { replace?: boolean }) => writeNode(instanceId ?? null, true, options?.replace),
		[writeNode],
	)

	/**
	 * Shows another view. The views show the same instances, so what is specific to one (the
	 * classification filter) is dropped; graph and navigation open on the selected instance, also
	 * when a viewer selected it meanwhile.
	 */
	const openView = useCallback(
		(next: InstanceView) => {
			setView(next)
			writeNode(next !== 'table' ? selectedInstanceId : null, false)
		},
		[writeNode, selectedInstanceId],
	)

	return useMemo(
		() => ({
			// Search params
			useCaseId,
			nodeId,
			searchTerm,
			classificationId,
			textQuery,

			// View state
			view,
			openView,
			isNodeView,

			// Selection shared with the host
			selectedInstanceId,
			hostRequest,
			clearHostRequest,
			reportSelection,

			// Graph data
			graph,
			graphIsLoading,
			filteredGraph,
			filteredGraphIsLoading,

			// Instance data
			instanceData,
			instanceDataProperties,

			// Navigation
			navigateToNode,
		}),
		[
			useCaseId,
			nodeId,
			searchTerm,
			classificationId,
			textQuery,
			view,
			openView,
			isNodeView,
			selectedInstanceId,
			hostRequest,
			clearHostRequest,
			reportSelection,
			graph,
			graphIsLoading,
			filteredGraph,
			filteredGraphIsLoading,
			instanceData,
			instanceDataProperties,
			navigateToNode,
		],
	)
}
