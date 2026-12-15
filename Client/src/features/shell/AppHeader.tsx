// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, Divider, Paper, Typography } from '@mui/material'
import UseCaseSelector from './UseCaseSelector'
import { ViewSwitch } from './ViewSwitch'
import { PendingChanges } from './PendingChanges'
import { useHeaderSlot } from './headerSlotContext'
import { useInstances } from '../instances/instancesContext'
import { ApplyingChanges, ArchivedInstances } from '../graphWrites/ArchivedInstancesDialog'

/** The width of the use case selector per layout. */
const SELECTOR_SX = {
	wide: { width: 260 },
	compact: { width: 220 },
	narrow: { flex: '0 1 220px', minWidth: 140 },
} as const

/**
 * The one bar of the module: the use case, the view, the controls of
 * the view shown, and the unsaved changes. It sits in the page flow, so nothing of it overlaps
 * the view below. Measured against the width of the app (see useHeaderLayout), it drops the
 * title and the labels as it gets narrower, and finally puts the view's controls on a second row.
 */
export default function AppHeader() {
	const { useCaseId, view, openView } = useInstances()
	const { setSlot, setHeader, layout } = useHeaderSlot()
	const wide = layout === 'wide'
	const narrow = layout === 'narrow'

	return (
		<Paper
			ref={setHeader}
			data-layout={layout}
			square
			elevation={0}
			sx={{
				zIndex: 30,
				display: 'flex',
				flexShrink: 0,
				flexWrap: narrow ? 'wrap' : 'nowrap',
				alignItems: 'center',
				columnGap: 1.5,
				rowGap: 1,
				minHeight: 60,
				py: narrow ? 1 : 0,
				px: 2,
				overflow: 'hidden',
				borderBottom: 1,
				borderColor: 'divider',
				// Measured at their natural width; only the spacer gives way.
				'& > :not([data-spacer])': { flexShrink: narrow ? undefined : 0 },
			}}
		>
			{wide && (
				<>
					<Typography variant="h6" noWrap sx={{ fontWeight: 700, fontSize: 18 }}>
						Instance Viewer
					</Typography>
					<Divider orientation="vertical" flexItem sx={{ my: 1.5 }} />
				</>
			)}

			<Box sx={SELECTOR_SX[layout]}>
				<UseCaseSelector />
			</Box>

			{useCaseId && <ViewSwitch view={view} openView={openView} iconOnly={!wide} />}

			{/* Grows into the free space, so the controls of the view sit on the right. */}
			<Box data-spacer sx={{ flex: '1 1 0', minWidth: 0 }} />

			{/* Narrow, on a row of its own below the others; empty while the view shown has no controls. */}
			<Box
				ref={setSlot}
				sx={{
					display: 'flex',
					alignItems: 'center',
					gap: 1,
					...(narrow && { order: 1, flexBasis: '100%', minWidth: 0, '&:empty': { display: 'none' } }),
				}}
			/>

			{/* Saved edits the event router has not decided on yet. */}
			<ApplyingChanges compact={!wide} />

			{/* Buffered edits belong to the page, so they are saved here and stay
			    reachable from both views. */}
			<PendingChanges compact={!wide} />

			<ArchivedInstances useCaseId={useCaseId} />
		</Paper>
	)
}
