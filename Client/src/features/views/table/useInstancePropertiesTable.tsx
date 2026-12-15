// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ReactNode, useCallback, useDeferredValue, useMemo, useState } from 'react'
import {
	useMaterialReactTable,
	type MRT_ColumnDef,
	type MRT_ColumnFiltersState,
	type MRT_PaginationState,
	type MRT_SortingState,
	type MRT_Updater,
} from '@cutting/material-react-table'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import {
	Guideline_Model_Enums_StorageType as StorageType,
	InstanceService_Api_Dto_BrowseItem as BrowseItem,
	InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Domain_Models_Enums_Accessibility as Accessibility,
	InstanceService_Domain_Models_Enums_PropertyRight as PropertyRight,
	InstanceService_Domain_Models_Navigation_FilterOperator as FilterOperator,
	NavigationService,
} from '../../../services/instance'
import LockOutlineIcon from '@mui/icons-material/LockOutlined'
import EditOutlinedIcon from '@mui/icons-material/EditOutlined'
import { Box, Checkbox, Chip, IconButton, Tooltip } from '@mui/material'
import { useGetClassification } from '../../../hooks'
import {
	accessibilityDotClasses,
	bufferEditOnBlur,
	bufferEditOnChange,
	pinnedNameState,
	propertySetHeaderProps,
	selectableRowProps,
	tableDefaults,
} from './tableSetup'
import { pendingCellSx } from '../../instances/pendingSx'
import { INSTANCE_NAME_FIELD, type InstanceEdits } from '../../instances/useInstanceEdits'
import { CellValue } from './components/CellValue'
import { BulkDeleteButton } from './components/BulkDeleteButton'
import { formatDate, formatTime, toIsoDate } from '../../../utils/dateValue'

/** Column key of the classification, which is not a guideline property. */
const INSTANCE_CLASS = 'InstanceClass'

/** One row: the instance id, the two static columns and one entry per property. */
type TableRow = { id: string } & Record<string, string>

interface PropertyColumn {
	/** The identifier of the property, which values, sorting and filters on the server are keyed by. */
	id: string
	name: string
	propertySetName: string
	isWritable: boolean
	isBoolean: boolean
	inputType: string
	enumValues: string[]
}

/** Rows per request when the whole list is read, the most the server sends at once. */
const EXPORT_PAGE = 1000

interface InstanceTableProps {
	useCaseId?: string
	/** The instances of the classification the views show; their rows are read page by page. */
	data: Instance[]
	/** With a filter on the graph: the table lists only these instances. */
	narrowTo?: string[] | null
	/** The buffer both table views share, so edits survive a change of the filter. */
	edits: InstanceEdits
	/** Opens the edit dialog of an instance. */
	onOpenInstance: (instanceId: string) => void
	/** The instance selected in the module, marked in its row. */
	selectedInstanceId?: string | null
	/** Called with the instance of a clicked row. */
	onSelectInstance?: (instanceId: string, classificationId?: string | null) => void
	/** Rendered on the left of the table toolbar. */
	renderToolbarActions?: () => ReactNode
}

/** The HTML input type a property is edited with. */
const getInputType = (storageType?: StorageType | null): string => {
	switch (storageType) {
		case StorageType.Integer:
		case StorageType.Real:
			return 'number'
		case StorageType.Date:
			return 'date'
		case StorageType.Time:
			return 'time'
		default:
			return 'text'
	}
}

/** What a cell shows: dates and times in the locale of the browser, the rest as stored. */
const formatCellValue = (column: PropertyColumn, value: string): string => {
	switch (column.inputType) {
		case 'date':
			return formatDate(value)
		case 'time':
			return formatTime(value)
		default:
			return value
	}
}

/**
 * Lists the instances of one classification with their properties, grouped by property
 * set as in the instance dialog. Cells are edited in place, see useInstanceEdits. The rows are
 * read page by page from the server, which also sorts, filters and searches them.
 */
export const useInstancePropertiesTable = ({
	useCaseId,
	data,
	narrowTo,
	edits: liveEdits,
	onOpenInstance,
	renderToolbarActions,
	selectedInstanceId,
	onSelectInstance,
}: InstanceTableProps) => {
	// Read at low priority: every keystroke in the edit dialog changes the buffer, and the
	// rows and columns below are built from it. Writing is unaffected by a snapshot that
	// lags behind, because the setters of the buffer are functional updates.
	const edits = useDeferredValue(liveEdits)

	const classificationId = data[0]?.classificationId ?? ''

	/** Defines which property columns exist and who may write them. */
	const { data: classificationData } = useGetClassification(useCaseId, encodeURIComponent(classificationId))

	/** Accessibility per instance, which the rows themselves do not carry. */
	const accessibilityById = useMemo(() => {
		const map = new Map<string, Instance['accessibility']>()
		data.forEach(instance => instance.id && map.set(instance.id, instance.accessibility))
		return map
	}, [data])

	/** In guideline order; properties the user may not read at all are left out. */
	const propertyColumns = useMemo<PropertyColumn[]>(
		() =>
			classificationData?.propertySets?.flatMap(propertySet =>
				(propertySet.properties ?? [])
					.filter(property => property.right !== PropertyRight.None && !!property.name && !!property.id)
					.map(property => {
						const storageType = property.storageType as unknown as StorageType
						return {
							id: property.id!,
							name: property.name!,
							propertySetName: propertySet.name ?? 'General',
							isWritable: property.right === PropertyRight.Write,
							isBoolean: storageType === StorageType.Boolean,
							inputType: getInputType(storageType),
							enumValues: (property.enumValues ?? []).map(value => value.name ?? ''),
						}
					}),
			) ?? [],
		[classificationData],
	)

	// What the server pages, sorts and filters; a new sorting, filter or search starts at the first page.
	const [pagination, setPagination] = useState<MRT_PaginationState>({ pageIndex: 0, pageSize: 10 })
	const [sorting, setSorting] = useState<MRT_SortingState>([])
	const [columnFilters, setColumnFilters] = useState<MRT_ColumnFiltersState>([])
	const [globalFilter, setGlobalFilter] = useState('')
	const toFirstPage = useCallback(() => setPagination(current => ({ ...current, pageIndex: 0 })), [])
	// Another classification or another filter on the graph lists other rows, from the first page.
	const narrowedTo = useMemo(() => narrowTo?.join('\n') ?? null, [narrowTo])
	const [listed, setListed] = useState({ classificationId, narrowedTo })
	if (listed.classificationId !== classificationId || listed.narrowedTo !== narrowedTo) {
		setListed({ classificationId, narrowedTo })
		toFirstPage()
	}
	const onSortingChange = useCallback((updater: MRT_Updater<MRT_SortingState>) => {
		setSorting(updater)
		toFirstPage()
	}, [toFirstPage])
	const onColumnFiltersChange = useCallback((updater: MRT_Updater<MRT_ColumnFiltersState>) => {
		setColumnFilters(updater)
		toFirstPage()
	}, [toFirstPage])
	const onGlobalFilterChange = useCallback((value: string | undefined) => {
		setGlobalFilter(value ?? '')
		toFirstPage()
	}, [toFirstPage])

	/** The key the server sorts and filters a column by. */
	const keyOf = useCallback(
		(columnId: string) =>
			columnId === INSTANCE_NAME_FIELD
				? 'name'
				: columnId === INSTANCE_CLASS
					? 'classification'
					: propertyColumns.find(column => column.name === columnId)?.id,
		[propertyColumns],
	)

	/** The list without its page: the classification, narrowed to the filtered graph, searched, filtered and sorted. */
	const listQuery = useMemo<BrowseQuery | null>(() => {
		if (!classificationId) return null
		return {
			classificationIds: [classificationId],
			instanceIds: narrowTo ?? null,
			search: globalFilter || null,
			filters: columnFilters.flatMap(filter => {
				const key = keyOf(filter.id)
				const value = String(filter.value ?? '')
				return key && value ? [{ propertyId: key, operator: FilterOperator.Contains, values: [value] }] : []
			}),
			sort: sorting.flatMap(sort => {
				const key = keyOf(sort.id)
				return key ? [{ key, descending: sort.desc }] : []
			}),
		}
	}, [classificationId, narrowTo, globalFilter, columnFilters, sorting, keyOf])

	// A change of the instances (an import, an edit elsewhere) reads the page again.
	const revision = useMemo(
		() => `${data.length}:${data.reduce((sum, instance) => sum + (instance.version ?? 0), 0)}`,
		[data],
	)

	const page = useQuery({
		queryKey: ['navBrowse', 'propertiesTable', useCaseId, listQuery, pagination, revision],
		queryFn: () =>
			NavigationService.browse(useCaseId!, {
				...listQuery!,
				skip: pagination.pageIndex * pagination.pageSize,
				take: pagination.pageSize,
			}),
		enabled: !!useCaseId && !!listQuery,
		placeholderData: keepPreviousData,
	})

	/** A row for the table: the item with the buffered edits applied. */
	const toRow = useCallback(
		(item: BrowseItem): TableRow => {
			const id = item.id!
			const properties = Object.fromEntries(
				propertyColumns.map(column => [column.name, edits.getEdit(id, column.name) ?? item.properties?.[column.id] ?? '']),
			)

			return {
				id,
				[INSTANCE_NAME_FIELD]: edits.getEdit(id, INSTANCE_NAME_FIELD) ?? item.name ?? '',
				[INSTANCE_CLASS]: classificationData?.name ?? '',
				...properties,
			}
		},
		[propertyColumns, edits, classificationData],
	)

	const rows = useMemo<TableRow[]>(() => page.data?.items?.map(toRow) ?? [], [page.data, toRow])

	/** Every row of the list, in its order, read page by page; for the export. */
	const readAllRows = useCallback(async (): Promise<TableRow[]> => {
		if (!useCaseId || !listQuery) return []
		const all: TableRow[] = []
		for (let skip = 0; ; skip += EXPORT_PAGE) {
			const result = await NavigationService.browse(useCaseId, { ...listQuery, skip, take: EXPORT_PAGE })
			all.push(...(result.items ?? []).map(toRow))
			if ((result.items?.length ?? 0) < EXPORT_PAGE || all.length >= (result.total ?? 0)) return all
		}
	}, [useCaseId, listQuery, toRow])

	const columns = useMemo<MRT_ColumnDef<TableRow>[]>(() => {
		const propertySets = propertyColumns.reduce<Record<string, PropertyColumn[]>>((sets, column) => {
			sets[column.propertySetName] = [...(sets[column.propertySetName] ?? []), column]
			return sets
		}, {})

		const propertySetColumns: MRT_ColumnDef<TableRow>[] = Object.entries(propertySets).map(
			([propertySetName, propertiesOfSet]) => ({
				header: propertySetName,
				muiTableHeadCellProps: propertySetHeaderProps,
				columns: propertiesOfSet.map(column => ({
					// The editor starts from the cell value, and a native date input only takes
					// YYYY-MM-DD, which a legacy DD.MM.YYYY value is not. Sorting needs it too.
					...(column.inputType === 'date'
						? { id: column.name, accessorFn: (row: TableRow) => toIsoDate(row[column.name]) }
						: { accessorKey: column.name }),
					header: column.name,
					enableEditing: column.isWritable && !column.isBoolean,
					...(column.enumValues.length > 0 && {
						editVariant: 'select' as const,
						editSelectOptions: column.enumValues,
					}),
					Header: () => (
						<div className="flex items-baseline gap-1">
							{!column.isWritable && (
								<Tooltip title="Property is readonly" placement="top">
									<LockOutlineIcon fontSize="small" />
								</Tooltip>
							)}
							{column.name}
						</div>
					),
					Cell: ({ row }) => {
						const isPending = edits.getEdit(row.original.id, column.name) !== undefined

						// Booleans toggle on a single click; there is nothing to type.
						if (column.isBoolean) {
							return (
								<Checkbox
									checked={row.original[column.name] === 'true'}
									disabled={!column.isWritable}
									size="small"
									sx={isPending ? pendingCellSx : undefined}
									onChange={event =>
										edits.setEdit(row.original.id, column.name, String(event.target.checked))
									}
								/>
							)
						}

						return (
							<CellValue
								value={formatCellValue(column, row.original[column.name])}
								isPending={isPending}
								isReadOnly={!column.isWritable}
							/>
						)
					},
					muiEditTextFieldProps: ({ row }) => ({
						...(column.enumValues.length > 0
							? { onChange: bufferEditOnChange(edits, row.original.id, column.name) }
							: { type: column.inputType }),
						...(column.inputType === 'date' || column.inputType === 'time'
							? { slotProps: { inputLabel: { shrink: true } } }
							: {}),
						// Compared in the editor's format, so opening a legacy date is no edit.
						onBlur: bufferEditOnBlur(
							edits,
							row.original.id,
							column.name,
							column.inputType === 'date'
								? toIsoDate(row.original[column.name])
								: row.original[column.name],
						),
					}),
				})),
			}),
		)

		return [
			{
				accessorKey: INSTANCE_NAME_FIELD,
				header: INSTANCE_NAME_FIELD,
				enableEditing: row => accessibilityById.get(row.original.id) !== Accessibility.ReadOnly,
				Cell: ({ row }) => {
					const accessibility = accessibilityById.get(row.original.id)

					return (
						<div className="flex items-center gap-1">
							<span className={accessibilityDotClasses(accessibility)} />
							<CellValue
								value={row.original[INSTANCE_NAME_FIELD]}
								isPending={edits.getEdit(row.original.id, INSTANCE_NAME_FIELD) !== undefined}
								isReadOnly={accessibility === Accessibility.ReadOnly}
							/>
						</div>
					)
				},
				muiEditTextFieldProps: ({ row }) => ({
					required: true,
					onBlur: bufferEditOnBlur(
						edits,
						row.original.id,
						INSTANCE_NAME_FIELD,
						row.original[INSTANCE_NAME_FIELD],
					),
				}),
			},
			{
				accessorKey: INSTANCE_CLASS,
				header: 'Instance Class',
				enableEditing: false,
				// One classification per table, by which the server neither sorts nor filters.
				enableSorting: false,
				enableColumnFilter: false,
				Cell: ({ row }) => (
					<Chip label={row.original[INSTANCE_CLASS]} size="small" variant="outlined" />
				),
			},
			...propertySetColumns,
		]
	}, [propertyColumns, accessibilityById, edits])

	const table = useMaterialReactTable({
		...tableDefaults,
		muiTableBodyRowProps: selectableRowProps(selectedInstanceId, onSelectInstance),
		columns,
		data: rows,
		getRowId: row => row.id,
		initialState: pinnedNameState(INSTANCE_NAME_FIELD),
		enableGlobalFilter: true,
		manualPagination: true,
		manualSorting: true,
		manualFiltering: true,
		rowCount: page.data?.total ?? 0,
		onPaginationChange: setPagination,
		onSortingChange,
		onColumnFiltersChange,
		onGlobalFilterChange,
		state: {
			pagination,
			sorting,
			columnFilters,
			globalFilter,
			isLoading: page.isLoading,
			showProgressBars: page.isFetching,
		},
		renderTopToolbarCustomActions: ({ table }) => (
			<Box className="flex flex-wrap items-center gap-2">
				{renderToolbarActions?.()}
				<BulkDeleteButton
					useCaseId={useCaseId}
					instances={table.getSelectedRowModel().rows.map(row => ({
						id: row.original.id,
						name: row.original[INSTANCE_NAME_FIELD],
					}))}
					onDeleted={deletedIds => {
						deletedIds.forEach(id => edits.discardInstance(id))
						table.resetRowSelection()
					}}
				/>
			</Box>
		),
		// No row click handler on purpose: a click has to focus the cell, like in a
		// spreadsheet. The action below is the way into the dialog.
		renderRowActions: ({ row }) => (
			<Tooltip title="Open instance">
				<IconButton size="small" onClick={() => onOpenInstance(row.original.id)}>
					<EditOutlinedIcon fontSize="small" />
				</IconButton>
			</Tooltip>
		),
	})

	return { table, readAllRows }
}
