// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { PluginRoot } from './features/host/PluginRoot';
import type { PluginProps } from './features/host/pluginProps';
import { InstancePropertiesViewer } from './features/propertiesViewer/InstancePropertiesViewer';
import ProgressSnackbar from './features/progress/ProgressSnackbar';

/** The viewer of the host's bar that shows and edits the selected instance (core-instance/PropertiesViewer). */
function PropertiesViewer(props: Readonly<PluginProps> = {}) {
	return (
		<PluginRoot plugin={props}>
			<ProgressSnackbar />
			<InstancePropertiesViewer />
		</PluginRoot>
	);
}

export default PropertiesViewer;
