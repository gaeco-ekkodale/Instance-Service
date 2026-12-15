// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, Button, IconButton, Paper, Tooltip } from '@mui/material'
import AddIcon from '@mui/icons-material/Add'
import FileDownloadIcon from '@mui/icons-material/FileDownload'
import { MaterialReactTable } from '@cutting/material-react-table'
import { Fragment, useMemo, useState } from 'react'
import { useFormattedTimestamp } from '../../../hooks/useFormattedTimestamp'
import { useInstances } from '../../instances/instancesContext'
import TableSearchbar from '../../shell/TableSearchbar'
import { downloadCsv, rowsToCsv, tableToCsv } from './csvExport'
import { TableInstanceDialogs } from './TableInstanceDialogs'
import { useInstancePropertiesTable } from './useInstancePropertiesTable'
import { useInstanceTable } from './useInstanceTable'

/**
 * The same instances as a spreadsheet. Which of the two tables shows depends on whether a
 * classification is picked: only then do its properties exist as columns.
 */
export const TableView = () => {
	const {
		view,
		useCaseId,
		classificationId,
		textQuery,
		instanceData,
		instanceDataProperties,
		navigateToNode,
		edits,
		selectedInstanceId,
		reportSelection,
	} = useInstances()
	const { getFormattedTimestamp } = useFormattedTimestamp()
	const [createOpen, setCreateOpen] = useState(false)

	// The table stays mounted, hidden, while the graph is shown, but is not fed: its rows are built
	// again for every instance on each change, which during an import would run every few seconds.
	const [shown, setShown] = useState({ instanceData, instanceDataProperties })
	if (view === 'table' && (shown.instanceData !== instanceData || shown.instanceDataProperties !== instanceDataProperties)) {
		setShown({ instanceData, instanceDataProperties })
	}

	// An opened instance would turn the create dialog into the "create with relation" flow.
	const startCreate = () => {
		navigateToNode(undefined)
		setCreateOpen(true)
	}

	/** Built on demand and not on each render; the properties table reads all its pages for it. */
	const exportCsv = async () => {
		const csv = classificationId ? rowsToCsv(propertiesTable, await readAllPropertyRows()) : tableToCsv(table)
		downloadCsv(csv, `table-dump_${getFormattedTimestamp()}.csv`)
	}

	// Under a filter on the graph, the properties table lists only the instances it found.
	const narrowTo = useMemo(
		() => (textQuery ? shown.instanceDataProperties.flatMap(instance => (instance.id ? [instance.id] : [])) : null),
		[textQuery, shown.instanceDataProperties],
	)

	// A function, not a node: it reads the table that is showing.
	const renderToolbarActions = () => (
		<Box className="flex items-center gap-2">
			<Button size="small" variant="contained" color="secondary" disableElevation startIcon={<AddIcon />} onClick={startCreate}>
				New
			</Button>
			<TableSearchbar instances={shown.instanceData} />
			<Tooltip title="Download CSV">
				<IconButton size="small" onClick={exportCsv}>
					<FileDownloadIcon fontSize="small" />
				</IconButton>
			</Tooltip>
		</Box>
	)

	const table = useInstanceTable({
		data: shown.instanceData,
		useCaseId: useCaseId ?? '',
		edits,
		onOpenInstance: navigateToNode,
		selectedInstanceId,
		onSelectInstance: reportSelection,
		renderToolbarActions,
	})

	const { table: propertiesTable, readAllRows: readAllPropertyRows } = useInstancePropertiesTable({
		data: shown.instanceDataProperties,
		narrowTo,
		useCaseId: useCaseId ?? '',
		edits,
		onOpenInstance: navigateToNode,
		selectedInstanceId,
		onSelectInstance: reportSelection,
		renderToolbarActions,
	})

	return (
		<>
			<Paper variant="outlined" className="flex h-full flex-col overflow-hidden rounded-md">
				{/* The key sits on a fragment: the props of MaterialReactTable admit no key. */}
				{classificationId ? (
					<Fragment key="properties-table">
						<MaterialReactTable table={propertiesTable} />
					</Fragment>
				) : (
					<Fragment key="instance-table">
						<MaterialReactTable table={table} />
					</Fragment>
				)}
			</Paper>
			{/* Only while showing: the dialogs render into a portal, which hiding the container
			    would not reach, and their focus trap would fight the graph's. */}
			{view === 'table' && (
				<TableInstanceDialogs createOpen={createOpen} onCloseCreate={() => setCreateOpen(false)} />
			)}
		</>
	)
}
