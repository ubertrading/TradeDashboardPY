# Primary Repository Rule

Always apply all code fixes and edits to the **primary repository**:
`d:\Documents\dev\TradeDashboard\TradeDashboardPY`

When the user shares a snapshot, backup, or temporary copy path (e.g., `d:\Documents\dev\temp\trade_dashboard - Copy (N)\...`), treat it strictly as **read-only reference/evidence** (logs, configs, screenshots, state diffs) to diagnose the issue. Apply the resulting code fixes only to `d:\Documents\dev\TradeDashboard\TradeDashboardPY` unless the user explicitly asks to edit the copy.
