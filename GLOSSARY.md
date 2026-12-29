# Chrono time series

An **observation** is a value at one UTC instant. A **gap** is the absence of an observation. A stored zero is an observation.

A **regular grid** defines allowed timestamps using a granularity. Factory grids use canonical UTC boundaries. A **calendar grid** uses the actual boundary instants resolved in a named zone. Each position on the grid is a **slot**. An **irregular series** accepts arbitrary UTC instants with tick precision.

**Explicit-point bounds** are the earliest and latest present timestamps, exposed as `MinDate` and `MaxDate`. Coverage between them may contain gaps.

A **segment write** assigns one value to every slot in an interval with an inclusive start and exclusive end. A **run** is a maximal group of adjacent slots with equal values. Gaps separate runs.

A **profile** selects a storage strategy for regular grids at creation. Compression changes memory use while preserving point presence and values.

A **bounded stepwise series** covers every slot between two inclusive limits. Its **change-points** describe run starts and include both limits.

An **aggregation plan** binds a source grid and observation window to a target grid and its calendar rules.

**Explicit resampling** maps observations to a requested target grid. It rejects multiple observations in one bucket. **Aggregation** combines observations in each nonempty bucket using a specified function. Arithmetic requires matching periods.
