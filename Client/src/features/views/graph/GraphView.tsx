// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box } from '@mui/material'
import { useCallback, useDeferredValue, useMemo, useState } from 'react'
import LoadingSpinner from '../../../components/feedback/LoadingSpinner'
import { useInstances } from '../../instances/instancesContext'
import { StillGraphViewer } from './webgl/StillGraphViewer'
import { applyPendingNames } from './pendingNames'

/**
 * The instances of the use case as a canvas. Reads them from the shared context, so it shows
 * the same values as the table, including the ones that are not saved yet.
 */
export const GraphView = () => {
	const {
		isNodeView,
		useCaseId,
		nodeId,
		textQuery,
		graph,
		graphIsLoading,
		filteredGraph,
		filteredGraphIsLoading,
		instanceData,
		navigateToNode,
		edits,
		hostRequest,
		clearHostRequest,
		reportSelection,
	} = useInstances()

	// Deferred, because typing a name rebuilds every node of the graph.
	const graphData = useDeferredValue(
		useMemo(() => applyPendingNames(filteredGraph ?? graph, edits), [filteredGraph, graph, edits]),
	)

	// The canvas stays mounted while the table is shown (see below), but is not fed: building its
	// nodes and edges and laying them out is what a change costs, and it is done once, when the
	// graph is shown again.
	const [canvasInput, setCanvasInput] = useState({ graphData, pendingInstanceIds: edits.editedInstanceIds })
	if (
		isNodeView &&
		(canvasInput.graphData !== graphData || canvasInput.pendingInstanceIds !== edits.editedInstanceIds)
	) {
		setCanvasInput({ graphData, pendingInstanceIds: edits.editedInstanceIds })
	}

	// The instance asked for in the URL, by the search in the header for one, or by the host, as a
	// viewer selected it, is selected in the graph and then dropped, so that it is not asked for again.
	const requested = nodeId ?? hostRequest
	const clearRequest = useCallback(() => {
		if (nodeId) navigateToNode(undefined)
		clearHostRequest()
	}, [nodeId, navigateToNode, clearHostRequest])

	const isBusy = graphIsLoading || filteredGraphIsLoading
	// The use case is loaded but holds nothing to show. Distinguished from a query that
	// simply matched nothing.
	const hasNoInstances = !isBusy && !!(filteredGraph ?? graph) && instanceData.length === 0

	// There is nothing to lay out before a use case is picked.
	if (!useCaseId) return null

	return (
		<>
			{hasNoInstances && (
				<Box className="pointer-events-none absolute inset-x-0 top-16 z-10 flex justify-center">
					<Box className="max-w-sm px-6 text-center">
						<p className="text-sm font-medium text-gray-400">
							{textQuery ? 'No matches for this query' : 'No data in this UseCase yet'}
						</p>
						<p className="mt-1 text-xs text-gray-400">
							{textQuery
								? 'Clear the query to see the full graph again.'
								: 'Choose Create on the left, then click anywhere on the canvas.'}
						</p>
					</Box>
				</Box>
			)}

			{/* Nothing to keep across loads: its layout is worked out from the data each time. */}
			{canvasInput.graphData?.instances && canvasInput.graphData.relations && (
				<StillGraphViewer
					instances={canvasInput.graphData.instances}
					relations={canvasInput.graphData.relations}
					useCaseId={useCaseId}
					pendingInstanceIds={canvasInput.pendingInstanceIds}
					requestedInstanceId={isNodeView ? requested : null}
					onRequestHandled={clearRequest}
					onSelectionChange={reportSelection}
				/>
			)}

			{/* Laid over the canvas rather than after it: a spinner of its own height would add
			    to the page and sit below the fold, where nobody sees it. */}
			{isBusy && <LoadingSpinner fullscreen={false} overlay={true} />}
		</>
	)
}
