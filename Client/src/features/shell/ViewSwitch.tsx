// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ToggleButton, ToggleButtonGroup, Tooltip } from '@mui/material'
import AccountTreeIcon from '@mui/icons-material/AccountTree'
import PolylineIcon from '@mui/icons-material/Polyline'
import TableChartIcon from '@mui/icons-material/TableChart'
import { requestLeave } from '../instances/leaveGuard'
import type { InstanceView } from '../instances/useInstanceData'

interface ViewSwitchProps {
	view: InstanceView
	/** Shows the view, opened on the selected instance (useInstanceData). */
	openView: (view: InstanceView) => void
	/** Icons only, the names as tooltips, for a narrow header. */
	iconOnly?: boolean
}

const VIEWS: { value: InstanceView; label: string; Icon: typeof PolylineIcon }[] = [
	{ value: 'navigation', label: 'Navigation', Icon: AccountTreeIcon },
	{ value: 'graph', label: 'Graph', Icon: PolylineIcon },
	{ value: 'table', label: 'Table', Icon: TableChartIcon },
]

/**
 * Switches between navigation, graph and table. They show the same instances of the use case, so
 * switching clears what is specific to one of them: the opened dialog and the filters. Graph and
 * navigation open on the selected instance, also when a viewer selected it meanwhile. A page of the
 * navigation view with unsaved changes asks first.
 */
export const ViewSwitch = ({ view, openView, iconOnly = false }: Readonly<ViewSwitchProps>) => {
	const selectView = (next: InstanceView) => {
		openView(next)
	}

	return (
		<ToggleButtonGroup
			exclusive
			size="small"
			aria-label="View"
			value={view}
			onChange={(_event, value: InstanceView | null) => value !== null && value !== view && requestLeave(() => selectView(value))}
			sx={{
				ml: 1,
				p: '3px',
				gap: '2px',
				bgcolor: '#EEF1F6',
				borderRadius: '9px',
				'& .MuiToggleButton-root': {
					gap: 0.75,
					px: iconOnly ? 1.25 : 1.75,
					height: 30,
					border: 0,
					borderRadius: '7px !important',
					textTransform: 'none',
					fontSize: 13,
					fontWeight: 500,
					color: '#3D4757',
				},
				'& .MuiToggleButton-root.Mui-selected, & .MuiToggleButton-root.Mui-selected:hover': {
					bgcolor: '#FFFFFF',
					color: 'primary.main',
					fontWeight: 600,
					boxShadow: '0 1px 3px rgba(14, 27, 51, 0.12)',
				},
			}}
		>
			{VIEWS.map(({ value, label, Icon }) => (
				<ToggleButton key={value} value={value} aria-label={label}>
					{iconOnly ? (
						<Tooltip title={label}>
							<Icon sx={{ fontSize: 16 }} />
						</Tooltip>
					) : (
						<>
							<Icon sx={{ fontSize: 16 }} />
							{label}
						</>
					)}
				</ToggleButton>
			))}
		</ToggleButtonGroup>
	)
}
