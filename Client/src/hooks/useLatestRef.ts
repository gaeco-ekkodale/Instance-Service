// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useLayoutEffect, useRef } from 'react';

/**
 * A ref that always holds the latest value, for callbacks that have to stay stable but read
 * current data.
 *
 * Written in a layout effect rather than during render, which React 19 forbids. The layout
 * effect still runs before every passive effect and event handler that could read it.
 */
export const useLatestRef = <T>(value: T) => {
	const ref = useRef(value);
	useLayoutEffect(() => {
		ref.current = value;
	});
	return ref;
};
