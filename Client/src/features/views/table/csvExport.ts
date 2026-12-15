// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { MRT_RowData, MRT_TableInstance } from '@cutting/material-react-table'

/**
 * Excel and Calc run a cell starting with = + - or @ as a formula, so those values are
 * prefixed with an apostrophe to stay text.
 */
const quote = (value: string) =>
	`"${(/^[=+\-@\t\r]/.test(value) ? `'${value}` : value).replace(/"/g, '""')}"`

/** The columns of a table that hold values, as shown. The display columns of material-react-table hold a checkbox and a menu. */
const valueColumns = <T extends MRT_RowData>(table: MRT_TableInstance<T>) =>
	table.getVisibleLeafColumns().filter(column => !column.id.startsWith('mrt-'))

/** The CSV of a header and rows of cells. */
export const toCsv = (header: string[], body: string[][]) => [header, ...body].map(row => row.map(quote).join(',')).join('\n')

/** The visible rows and columns of a table, in the order they are shown. */
export const tableToCsv = <T extends MRT_RowData>(table: MRT_TableInstance<T>) => {
	const columns = valueColumns(table)
	return toCsv(
		columns.map(column => String(column.columnDef.header ?? '')),
		table.getRowModel().rows.map(row => columns.map(column => String(row.getValue(column.id) ?? ''))),
	)
}

/** Rows read apart from the table, e.g. every page of it, in the visible columns of the table. */
export const rowsToCsv = <T extends MRT_RowData>(table: MRT_TableInstance<T>, rows: T[]) => {
	const columns = valueColumns(table)
	return toCsv(
		columns.map(column => String(column.columnDef.header ?? '')),
		rows.map((row, index) => columns.map(column => String(column.accessorFn?.(row, index) ?? ''))),
	)
}

/** Hands a file to the browser without a server round trip. */
export const downloadCsv = (csv: string, filename: string) => {
	// The BOM is what makes Excel read the file as UTF-8 instead of the local codepage.
	const href = URL.createObjectURL(new Blob([`\uFEFF${csv}`], { type: 'text/csv;charset=utf-8' }))

	Object.assign(document.createElement('a'), { href, download: filename }).click()
	// Released late: revoking the URL right after the click can cancel the download.
	setTimeout(() => URL.revokeObjectURL(href), 1000)
}
