# Aion time series

An **observation** is a value at one UTC instant. A **gap** is the absence of an observation. A stored zero is an observation.

A **regular grid** defines allowed timestamps using a granularity. Factory grids default to canonical UTC boundaries. Every series has a **series time zone**, which is UTC unless chosen. It supplies the offset at each observation and the rules for local calendar boundaries. Through the hour, slots follow elapsed UTC time even when the displayed hour repeats or disappears. A **calendar grid** uses the actual boundary instants resolved in a named zone. Each position on the grid is a **slot**. An **irregular series** accepts arbitrary UTC instants with tick precision.

A **projection** reads the same observations as UTC points or zoned points in either timestamp API. Projection preserves bucket membership.

**Explicit-point bounds** are the earliest and latest present timestamps, exposed as `MinDate` and `MaxDate`. Coverage between them may contain gaps.

A **segment write** assigns one value to every slot in an interval with an inclusive start and exclusive end. A **run** is a maximal group of adjacent slots with equal values. Gaps separate runs.

A **profile** selects a storage strategy for regular grids at creation. Compression changes memory use while preserving point presence and values.

**Contiguous coverage** means at least one observation and no missing grid slots between observations. A **change point** is the first observation of a run, including the first after a gap.

An **aggregation plan** binds a source grid and observation window to a target grid and its calendar rules.

**Explicit resampling** maps observations to a requested target grid. It rejects multiple observations in one bucket. **Aggregation** combines observations in each nonempty bucket using a specified function. Arithmetic requires matching granularities.
