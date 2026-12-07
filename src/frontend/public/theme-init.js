// Applies the theme before first paint (external file so the CSP can forbid inline scripts).
try {
  var t = localStorage.getItem('sl.theme') || 'system'
  if (t === 'dark' || (t === 'system' && matchMedia('(prefers-color-scheme: dark)').matches)) document.documentElement.classList.add('dark')
} catch (e) {}
