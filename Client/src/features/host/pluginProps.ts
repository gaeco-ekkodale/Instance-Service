// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { ComponentType } from 'react'

// The props the PluginHost passes to every app and viewer, as its Client/src/context/PluginProps.tsx
// defines them. Every one is optional here: the module also runs on its own and in a host without
// the viewer bar.

/** What is selected, shared by the app and the viewers. */
export type Selection = { nodeId: string; classification?: string; useCaseId?: string }

/** A file to show; an app passes a file it owns as a `blob:` URL. */
export type FileRef = { url: string; format?: string; mimeType?: string; title?: string }

export type SelectOptions = {
	/** Opens the viewer bar next to the app. */
	showViewers?: boolean
	/** The viewer to show in the bar, by its plugin id `<client id>/<module>`. */
	viewer?: string
}

/** A viewer the host can show. */
export type ViewerInfo = {
	/** Plugin id `<client id>/<module>`. */
	id: string
	title: string
	/** Classification IRIs; a trailing `*` matches a prefix. */
	classifications: string[]
	formats: string[]
	/** When a node has something for the viewer: nodes at the other end of `relation`. */
	indicator?: { direction: 'incoming' | 'outgoing'; relation: string }
}

export type PluginProps = {
	selection?: Selection | null
	select?: (selection: Selection | null, options?: SelectOptions) => void
	FileViewer?: ComponentType<{ file: FileRef }>
	viewers?: ViewerInfo[]
}

/** Whether a classification matches one of the patterns of a viewer; a trailing `*` matches a prefix. */
export const matchesClassification = (patterns: readonly string[], classification: string | null | undefined) =>
	!!classification &&
	patterns.some(pattern => (pattern.endsWith('*') ? classification.startsWith(pattern.slice(0, -1)) : pattern === classification))
