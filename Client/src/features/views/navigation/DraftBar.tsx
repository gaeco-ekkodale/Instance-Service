// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import LockClockIcon from '@mui/icons-material/LockClock'
import { Button, Paper, Stack, Typography } from '@mui/material'
import { useEffect, useRef, useState } from 'react'
import { notify } from '../../progress/progressBoard'
import type { PageDraft } from './usePageDraft'

/** Warn this long before the lock ends. */
const WARN_MS = 2 * 60_000

const remaining = (until: number, now: number) => {
	const seconds = Math.max(0, Math.round((until - now) / 1000))
	return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`
}

/**
 * The unsaved changes of the page: how many, Save and Discard, and how long the elements stay
 * locked for the user. Shortly before the lock ends the user is warned once; any further change
 * extends it.
 */
export function DraftBar({ draft }: Readonly<{ draft: PageDraft }>) {
	const [now, setNow] = useState(() => Date.now())
	const warned = useRef<number | undefined>(undefined)

	useEffect(() => {
		if (!draft.lockExpiresAt) return
		const timer = setInterval(() => setNow(Date.now()), 1000)
		return () => clearInterval(timer)
	}, [draft.lockExpiresAt])

	useEffect(() => {
		if (!draft.lockExpiresAt || warned.current === draft.lockExpiresAt) return
		if (draft.lockExpiresAt - now < WARN_MS) {
			warned.current = draft.lockExpiresAt
			notify({
				severity: 'warning',
				title: 'Your lock ends in less than 2 minutes',
				detail: 'Save, or keep editing to extend it.',
			})
		}
	}, [now, draft.lockExpiresAt])

	if (draft.count === 0) return null
	const errors = Object.keys(draft.errors).length

	return (
		<Paper elevation={6} sx={{ position: 'sticky', bottom: 0, zIndex: 2, px: 2, py: 1, borderTop: 1, borderColor: 'divider' }} square>
			<Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
				<Typography variant="body2" sx={{ fontWeight: 600 }}>
					{draft.count} unsaved change{draft.count === 1 ? '' : 's'}
				</Typography>
				{errors > 0 && (
					<Typography variant="body2" color="error">
						{errors} could not be saved — see the marked entries
					</Typography>
				)}
				{draft.lockExpiresAt && (
					<Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
						<LockClockIcon fontSize="small" color={draft.lockExpiresAt - now < WARN_MS ? 'warning' : 'action'} />
						<Typography variant="body2" color="text.secondary">
							locked for you {remaining(draft.lockExpiresAt, now)}
						</Typography>
					</Stack>
				)}
				<Stack direction="row" spacing={1} sx={{ ml: 'auto' }}>
					<Button variant="outlined" onClick={draft.discard} disabled={draft.isSaving}>
						Discard
					</Button>
					<Button variant="contained" onClick={() => void draft.save()} disabled={draft.isSaving}>
						Save
					</Button>
				</Stack>
			</Stack>
		</Paper>
	)
}
