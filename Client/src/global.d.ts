declare module '*.css'

// Images
declare module '*.svg'

// Web workers bundled into the chunk that starts them (Vite's ?worker&inline)
declare module '*?worker&inline' {
	const WorkerConstructor: new () => Worker
	export default WorkerConstructor
}
