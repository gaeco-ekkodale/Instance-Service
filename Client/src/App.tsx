// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Suspense } from 'react';
import { Route, Routes } from 'react-router-dom';
import LoadingSpinner from './components/feedback/LoadingSpinner';
import ConsumptionProgressSnackbar from './features/consumptionProgress/ConsumptionProgressSnackbar';
import { PluginRoot } from './features/host/PluginRoot';
import type { PluginProps } from './features/host/pluginProps';
import InstancesPage from './pages/InstancesPage';

/** Read defensively: standalone, or in a host without the viewer bar, the props are missing. */
function App(props: Readonly<PluginProps> = {}) {
	return (
		<div>
			<Routes>
				<Route
					path="/*"
					element={
						<PluginRoot plugin={props}>
							<ConsumptionProgressSnackbar />
							<Suspense fallback={<LoadingSpinner fullscreen={true} />}>
								<InstancesPage />
							</Suspense>
						</PluginRoot>
					}
				/>
			</Routes>
		</div>
	);
}

export default App;
