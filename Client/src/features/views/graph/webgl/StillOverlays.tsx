// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useRef } from 'react';
import type { StillGraph } from './stillGraph';

interface RenameInputProps {
	still: StillGraph;
	instanceId: string;
	initial: string;
	onCommit: (name: string) => void;
	onCancel: () => void;
}

/** A name field laid over the instance, following it while the view moves. */
export function RenameInput({ still, instanceId, initial, onCommit, onCancel }: Readonly<RenameInputProps>) {
	const ref = useRef<HTMLInputElement>(null);
	const done = useRef(false);

	useEffect(() => {
		const input = ref.current;
		if (!input) return;
		// Over the name of a card, else across the circle.
		const place = () => {
			const box = still.boxOf(instanceId);
			if (!box) return;
			const width = box.card ? Math.max(180, box.halfWidth * 2 - 12) : Math.max(220, Math.min(420, box.halfWidth * 2 - 16));
			const top = box.card ? box.y - box.halfHeight + Math.max(26, box.halfHeight * 0.42) : box.y - 18;
			input.style.width = `${width}px`;
			input.style.transform = `translate(${Math.round(box.x - width / 2)}px, ${Math.round(top)}px)`;
		};
		place();
		input.focus();
		input.select();
		still.sigma.on('afterRender', place);
		return () => {
			still.sigma.off('afterRender', place);
		};
	}, [still, instanceId]);

	const finish = (save: boolean) => {
		if (done.current) return;
		done.current = true;
		const name = ref.current?.value.trim() ?? '';
		if (save && name && name !== initial) onCommit(name);
		else onCancel();
	};

	return (
		<input
			ref={ref}
			aria-label="Name"
			defaultValue={initial}
			onKeyDown={event => {
				event.stopPropagation();
				if (event.key === 'Enter') finish(true);
				if (event.key === 'Escape') finish(false);
			}}
			onBlur={() => finish(true)}
			className="absolute left-0 top-0 z-30 h-9 rounded-md border-2 border-primary bg-white px-2 text-[15px] font-bold text-gray-900 shadow-lg outline-none"
		/>
	);
}
