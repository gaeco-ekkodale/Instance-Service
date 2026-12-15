// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, Paper } from '@mui/material';
import EmptyState from '../components/EmptyState';
import { InstancesProvider } from '../features/instances/InstancesProvider';
import { useInstances } from '../features/instances/instancesContext';
import AppHeader from '../features/shell/AppHeader';
import { useUseCases } from '../features/shell/useUseCases';
import { HeaderSlotProvider } from '../features/shell/headerSlot';
import Tour from '../features/tour/Tour';
import { TOUR_KEY, TOUR_MODULE_NAME, TOUR_PANELS } from '../features/tour/tourContent';
import { GraphView } from '../features/views/graph/GraphView';
import { NavigationView } from '../features/views/navigation/NavigationView';
import { TableView } from '../features/views/table/TableView';

/**
 * The views of the instances, switched by the header. Graph and table stay mounted, so switching
 * keeps the graph layout as well as the table's sorting and filters; the navigation view is mounted
 * while shown and opens on the selected instance.
 */
function Views() {
	const { useCaseId, view } = useInstances();
	const { data: useCases } = useUseCases();

	if (!useCaseId && useCases?.length === 0)
		return (
			<Box className="flex flex-1 justify-center pt-40">
				<EmptyState
					title="No use case available"
					description="This app has no use case assigned, or your user groups have no rights in the use cases assigned to it."
					footnote="An admin assigns use cases to the app instance in PlatformConfig."
				/>
			</Box>
		);

	if (!useCaseId)
		return (
			<Box className="flex flex-1 justify-center pt-40">
				<EmptyState
					title="Browse and edit your data"
					description="Pick a UseCase in the toolbar above to open its graph."
				/>
			</Box>
		);

	return (
		<Box className="relative min-h-0 flex-1">
			<Box className={`h-full ${view === 'graph' ? '' : 'hidden'}`}>
				<GraphView />
			</Box>
			<Box className={`h-full p-3 ${view === 'table' ? '' : 'hidden'}`}>
				<TableView />
			</Box>
			{view === 'navigation' && (
				<Box className="h-full p-3">
					<Paper elevation={2} className="h-full overflow-hidden rounded-md">
						<NavigationView />
					</Paper>
				</Box>
			)}
		</Box>
	);
}

function InstancesPage() {
	return (
		<InstancesProvider>
			{/* Fixed to the bottom right of the viewport; the panel is non-modal, so the
			    tutorial can be followed while actually clicking through the graph. */}
			<Tour tourKey={TOUR_KEY} moduleName={TOUR_MODULE_NAME} panels={TOUR_PANELS} />

			{/* The host navigation takes the first 4rem of the viewport. */}
			<HeaderSlotProvider>
				<Box className="flex h-[calc(100vh-4rem)] flex-col">
					<AppHeader />
					<Views />
				</Box>
			</HeaderSlotProvider>
		</InstancesProvider>
	);
}

export default InstancesPage;
