# SmiSorter

A .NET 8 console application that performs a stable external merge sort on tab-separated text files. The numeric sort key is always the **third TSV column**. All original row text and columns are preserved.

The project can be run directly with .NET 8 or as a Docker container. Docker does not bind the application to one input file: mount a folder and pass different input/output paths on every run.

## Requirements

### Run without Docker
- .NET 8 SDK
- Enough disk space for temporary sorted runs and the final output

### Run with Docker
- Docker Desktop (Windows/macOS) or Docker Engine (Linux)
- Enough disk space for temporary sorted runs and the final output

## Build with Docker

Run these commands from the project root, where `Dockerfile` is located:

```powershell
docker build -t smi-sorter .
```

## Run with Docker on Windows

Create a folder for input and output files, for example `D:\Data`, and put the source file there.

```powershell
docker run --rm `
  -v "D:\Data:/data" `
  smi-sorter `
  --input /data/input.smi `
  --output /data/sorted.smi `
  --memory-mb 1024
```

The `-v "D:\Data:/data"` option makes the Windows folder available inside the container as `/data`. The input and output paths passed to SmiSorter must use the container path (`/data/...`), not the Windows path.

To sort another file, keep the same Docker image and change only the file names:

```powershell
docker run --rm `
  -v "D:\Data:/data" `
  smi-sorter `
  --input /data/another-file.smi `
  --output /data/another-file-sorted.smi `
  --memory-mb 1024
```

You can also use a single-line command:

```powershell
docker run --rm -v "D:\Data:/data" smi-sorter --input /data/input.smi --output /data/sorted.smi --memory-mb 1024
```

## Optional Docker settings

The application accepts these command-line options:

- `--input <path>`: input TSV/SMI file (required).
- `--output <path>`: output file (required).
- `--memory-mb <number>`: target memory budget for chunk records; default `1024`, minimum `64`.
- `--temp-dir <path>`: directory for temporary run files. By default, `.smisorter-temp` is created beside the output file.
- `--fan-in <number>`: maximum number of temporary runs merged at once; default `32`, clamped to `2..128`.

The `--memory-mb` option is the sorter's internal target budget, not a hard Docker or operating-system memory limit. Docker memory limits can be configured separately, but should be set higher than the internal budget to leave room for the .NET runtime and I/O buffers.

## Run without Docker

```powershell
dotnet build .\src\SmiSorter\SmiSorter.csproj -c Release

dotnet run --project .\src\SmiSorter\SmiSorter.csproj -c Release -- `
  --input "D:\Data\input.smi" `
  --output "D:\Data\sorted.smi" `
  --memory-mb 1024
```

## Algorithm

1. Read the input sequentially, one line at a time.
2. Parse the third tab-separated field as an invariant-culture `decimal`.
3. Accumulate a bounded chunk, sort it by `(third-column value, original row number)`, and write a binary temporary run.
4. Merge runs using a priority queue. If there are more runs than the configured fan-in, perform multiple merge passes.
5. Write one UTF-8 output file and atomically move it into the requested output path after successful completion.

The original line is written unchanged (apart from normalizing line endings to the platform's newline). Sorting is stable: rows with equal numeric keys retain their original order.

## Input assumptions

- Each non-empty data record must have at least three tab-separated columns.
- The third column must be a valid `decimal` using `.` as the decimal separator; exponent notation is accepted within the `decimal` range.
- There is no special header handling. If a header exists, its third field must also be numeric or it will be rejected.
- Empty/malformed rows and non-numeric third-column values cause an error with the source line number.

## Memory and disk

`--memory-mb` is a target budget for chunk records, not a hard operating-system memory limit. The sorter uses approximately 65% of that value as its estimated record budget to leave headroom for .NET runtime objects and I/O buffers. Actual process memory can be higher, especially for unusually long rows. Temporary disk usage can be substantial: allow space for the input-sized sorted runs, intermediate merge output, and final output. Temporary files are retained in the work directory if sorting fails, for diagnostics; successful runs clean them up.

When running in Docker, temporary files are written inside the mounted data folder by default, so they remain on the host disk and have enough space available alongside the input and output files.

## Exit codes

- `0`: success
- `1`: processing error
- `2`: invalid command line
