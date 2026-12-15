// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/**
 * A colour the PluginHost sets on the root for every module, so that all share one scheme; the
 * host's own default when the module runs on its own. Read when this module is loaded, which in
 * the host is after its stylesheet applied.
 */
const hostColour = (name: string, fallback: string) => {
	if (typeof document === 'undefined') return fallback;
	return getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;
};

/** The colours of the host, as values for what needs them as values: MUI's shades, the canvas. */
export const HOST_PRIMARY = hostColour('--app-color-primary', '#0d0599');
export const HOST_SECONDARY = hostColour('--app-color-secondary', '#98cdfa');
export const HOST_LIGHT = hostColour('--app-color-light', '#f5f7f9');

/** Text: dark and neutral, so that a bright primary colour of the host does not tint every line. */
export const TEXT_COLOUR = '#0E1B33';
