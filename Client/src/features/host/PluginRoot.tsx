// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import '../../index.css';
import { ThemeProvider } from '@emotion/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ReactNode, useLayoutEffect, useMemo } from 'react';
import { useAuth } from 'react-oidc-context';
import { OpenAPI as InstanceAPI } from '../../services/instance/core/OpenAPI';
import { defaultTheme } from '../../styles/themes/defaultTheme';
import { HostContext, type Host } from './hostContext';
import type { PluginProps } from './pluginProps';

// Not refetched when the window regains focus: the graph hub announces every change of the open
// use case (see useGraphChangeNotifications), so there is nothing to catch up on, and a refetch on
// focus would read the whole graph again each time the user comes back from another tab.
const queryClient = new QueryClient({
	defaultOptions: { queries: { refetchOnWindowFocus: false } },
});

InstanceAPI.BASE = import.meta.env.VITE_INSTANCE_SERVER_URL;

interface PluginRootProps {
	/** The props the host passed to the exposed module; missing standalone. */
	plugin: Readonly<PluginProps>;
	children: ReactNode;
}

/**
 * What every exposed module of the client sets up: the token of the API client, the theme, the
 * host's selection and viewers, and the query client.
 */
export function PluginRoot({ plugin, children }: Readonly<PluginRootProps>) {
	const auth = useAuth();
	const accessToken = auth.user?.access_token;

	const { selection, select, viewers } = plugin;
	const host = useMemo<Host>(
		() => ({ selection: selection ?? null, select: (next, options) => select?.(next, options), viewers: viewers ?? [] }),
		[selection, select, viewers],
	);

	// A layout effect runs before the passive effects of the whole tree, where the queries
	// of the child components start their requests - so these always carry the current token.
	useLayoutEffect(() => {
		InstanceAPI.TOKEN = accessToken || undefined;
	}, [accessToken]);

	return (
		// No CssBaseline: its global body styles would change the host's page, e.g. the font of its menu,
		// as soon as a module of this client loads. The host sets the base; Tailwind's preflight the rest.
		<ThemeProvider theme={defaultTheme}>
			<HostContext.Provider value={host}>
				<QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
			</HostContext.Provider>
		</ThemeProvider>
	);
}
