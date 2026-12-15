// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { createTheme, darken, lighten } from '@mui/material';
import { HOST_PRIMARY, HOST_SECONDARY, TEXT_COLOUR } from '../hostColours';
import { buttonComponents } from './buttons';

interface ThemeColors {
	primaryColor: string;
	secondaryColor: string;
	backgroundColor: string;
	primaryColorDark: string;
	secondaryColorLight: string;
	primaryColorLight: string;
}

/** The colours of the PluginHost, which every module shares. */
export const Themecolors: ThemeColors = {
	backgroundColor: '#FFFFFF',
	primaryColor: HOST_PRIMARY,
	secondaryColorLight: lighten(HOST_SECONDARY, 0.3),
	secondaryColor: HOST_SECONDARY,
	primaryColorDark: darken(HOST_PRIMARY, 0.25),
	primaryColorLight: lighten(HOST_PRIMARY, 0.4),
};

const baseTheme = {
	palette: {
	  action: {
		disabled: TEXT_COLOUR,
	  },
	  primary: {
		main: Themecolors.primaryColor,
		light: Themecolors.primaryColorLight,
	  },
	  secondary: {
		main: Themecolors.secondaryColor,
		light: Themecolors.secondaryColorLight,
	  },
	  error: {
		main: '#f44336', // Standard red for error
	  },
	  warning: {
		main: '#ffa726', // Standard orange for warning
	  },
	  background: {
		default: '#FFFFFF',
	  },
	  text: {
		primary: TEXT_COLOUR,
		disabled: TEXT_COLOUR,
	  },
	  body: { backgroundColor: '#313131' },
	},
	typography: {
	  allVariants: {
		color: TEXT_COLOUR,
	  },
	  h5: {
		color: TEXT_COLOUR,
	  },
	},
  };
  
  export const defaultTheme = createTheme({
	components: {
		...buttonComponents,
	  MuiTooltip: {
		styleOverrides: {
		  tooltip: {
			backgroundColor: '#FFFFFF',
			fontSize: 15,
			color: TEXT_COLOUR,
			boxShadow: '0 0 10px rgba(0, 0, 0, 0.2)',
		  },
		},
	  },
	  MuiTabs: {
		styleOverrides: {
		  root: {
			'&.edit-tabs': { height: '5vh' },
		  },
		},
	  },
	  MuiIcon: {
		styleOverrides: {
		  colorPrimary: '#FFFFFF',
		  root: {
			color: '#FFFFFF',
		  },
		},
	  },
	  MuiSvgIcon: {
		styleOverrides: {
		  root: {
			'&.delete-icon': { color: '#FFFFFF !important' },
		  },
		},
	  },
	},
	...baseTheme,
  });  

export const MuiFormThemeEnabled = createTheme({
	...baseTheme,
});
