// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Autocomplete, Box, CircularProgress, TextField, Typography, createFilterOptions } from '@mui/material';
import { Route } from '../../routes/instancesRoute';
import { type InstanceService_Api_Dto_UseCase as UseCase } from '../../services/instance';
import { useState } from 'react';
import { useNavigate, createSearchParams } from 'react-router-dom';
import { requestLeave } from '../instances/leaveGuard';
import { useUseCases } from './useUseCases';

export default function UseCaseSelector() {
	const { data: useCases, isLoading, isError } = useUseCases();
	const [selectedUseCase, setSelectedUseCase] = useState<UseCase | null>(null);

	const navigate = useNavigate();

	const { useCaseId } = Route.useSearch();

	// A page of the navigation view with unsaved changes asks first.
	const handleUseCaseChange = (newValue: UseCase | null) => requestLeave(() => changeUseCase(newValue));

	const changeUseCase = (newValue: UseCase | null) => {
		let searchParams = '';
		if(newValue) {
			const params = createSearchParams({useCaseId: `${newValue?.id}`}, );
			searchParams = `?${params.toString()}`;
		}
		navigate({
			pathname: Route.path,
			search: searchParams,
		});
		setSelectedUseCase(newValue);
	};

	// Follows the use case in the URL once it or the list changes, adjusted while rendering.
	// Starts out unset, so the first render takes it over as well.
	const [selectionSources, setSelectionSources] = useState<readonly unknown[] | null>(null);
	if (selectionSources === null || selectionSources[0] !== useCaseId || selectionSources[1] !== useCases) {
		setSelectionSources([useCaseId, useCases]);
		if (useCaseId) {
			const useCase = useCases?.find((useCase) => useCase.id === useCaseId);
			setSelectedUseCase(useCase ?? null);
		}
	}

	const filterOptions = createFilterOptions({
		matchFrom: 'any',
		stringify: (option: UseCase) => option.name ?? '',
	});

	if (isLoading) {
		return <CircularProgress />;
	}

	if (isError) {
		return <Typography color="error">Failed to load use cases.</Typography>;
	}

	return (
		useCases && (
			<Autocomplete
				onChange={(_event, newValue) => {
					handleUseCaseChange(newValue);
				}}
				className="w-full border-red-400"
				sx={{ borderColor: 'red' }}
				value={selectedUseCase}
				options={useCases}
				getOptionLabel={(option) => option.name ?? ''}
				filterOptions={filterOptions}
				noOptionsText="No use case available"
				// The name and, below it, the description; the closed field shows the name only.
				renderOption={({ key, ...props }, option) => (
					<Box component="li" key={key} {...props} sx={{ display: 'block !important', py: 0.75 }}>
						<Typography sx={{ fontSize: 14, fontWeight: 600 }} noWrap>
							{option.name}
						</Typography>
						{option.description && (
							<Typography sx={{ fontSize: 12.5, color: 'text.secondary' }} noWrap>
								{option.description}
							</Typography>
						)}
					</Box>
				)}
				renderInput={(params) => (
					<TextField
						{...params}
						size="small"
						placeholder="Choose a UseCase"
						variant="outlined"
						sx={{ '& .MuiOutlinedInput-root': { height: 36, borderRadius: '8px', fontSize: 14, fontWeight: 600 } }}
					/>
				)}
			/>
		)
	);
}
