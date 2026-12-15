// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { createContext, useContext } from 'react'
import type { Selection, SelectOptions, ViewerInfo } from './pluginProps'

/** What the views use of the host: the shared selection and the viewers it can show. */
export interface Host {
	/** The selection the host holds; null standalone or when nothing is selected. */
	selection: Selection | null
	/** Reports a selection to the host; does nothing standalone. */
	select: (selection: Selection | null, options?: SelectOptions) => void
	/** The viewers the user may open; empty standalone. */
	viewers: readonly ViewerInfo[]
}

const STANDALONE: Host = { selection: null, select: () => undefined, viewers: [] }

export const HostContext = createContext<Host>(STANDALONE)

/** The host's selection and viewers, or their standalone defaults. */
export const useHost = () => useContext(HostContext)

/** Plugin id of this client's properties viewer: the client core-instance and the exposed module. */
export const PROPERTIES_VIEWER_ID = 'core-instance/PropertiesViewer'

/** Whether the host shows the properties viewer next to the app, which then edits single instances. */
export const useHostEditsProperties = () => useHost().viewers.some(viewer => viewer.id === PROPERTIES_VIEWER_ID)
