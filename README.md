
# Paradox Heightmap Stitcher

A high-performance C# tool designed to extract, stitch, and convert massive heightmap data from Paradox Interactive's "Project Caesar" (Europa Universalis V) format into usable 16-bit TIFF images.

![License](https://img.shields.io/badge/license-MIT-blue.svg) ![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-lightgrey) ![NET](https://img.shields.io/badge/.NET-10.0-purple)

## Prerequisites

*   **.NET 9.0 SDK** (or .NET 10 Preview)
*   A valid `heightmap.bin` and `heightmap.info` file (usually found in `game\in_game\gfx\terrain2\terrain_cache\`).

## Installation & Build

1.  Clone the repository:
    ```bash
    git clone https://github.com/YourUsername/ParadoxHeightmapStitcher.git
    cd ParadoxHeightmapStitcher
    ```

2.  Build the project (Release mode is recommended for speed):
    ```bash
    dotnet build -c Release
    ```

3.  The executable will be located in:
    `bin/Release/net10.0/HeightMapDecoder.exe`

## How to Use

Run the executable from your terminal or double-click it. The tool is interactive and will ask for 4 inputs:

1.  **Input Folder:** The directory where your `heightmap.bin` and `heightmap.info` are located.
2.  **Output Folder:** Where you want the resulting `.tif` files saved.
3.  **Start LOD:** The extraction starting point.
    *   `0` = Full Resolution (65k x 32k). **Warning: ~4GB file.**
    *   `1` = Half Resolution (32k x 16k).
    *   `2+` = Smaller...
4.  **End LOD:** The stopping point.
    *   Enter `-1` to extract all available LODs found in the info file.

### Example Output

```text
==============================================
      Paradox Heightmap Stitcher Tool
==============================================

[1/4] Enter Input Folder: C:\Games\EU5\terrain_cache
   -> Found heightmap files.

[2/4] Enter Output Folder: C:\Modding\Exports

[3/4] Enter Start LOD (0 = Highest): 0

[4/4] Enter End LOD (-1 = All): 2

----------------------------------------------
Starting Processing...
----------------------------------------------
Parsing info file... Done.
Source Resolution: 65536 x 32768
Total Tiles:       131072

--- Processing LOD 0: 65536x32768 ---
Stitching: 131072/131072 tiles (100.0%)
Stitching done. Streaming to TIFF...
Streaming raw data into image memory...
Saving C:\Modding\Exports\heightmap_lod0.tif...
-> Success: heightmap_lod0.tif

--- Processing LOD 1: 32768x16384 ---
...
```

## Important Notes

*   **Disk Space:** LOD 0 is **uncompressed** for performance reasons. The output `.tif` file will be approximately **4.2 GB**. Ensure you have enough disk space.
*   **Memory:** While the tool is optimized, processing LOD 0 requires a decent amount of RAM (approx 1-2GB peak) to handle the row buffers and caching.
*   **Format:** The output is 
## License

[MIT](LICENSE)
