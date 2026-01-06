using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Tiff.Constants;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

Console.ForegroundColor = ConsoleColor.Cyan;
Console.WriteLine("==============================================");
Console.WriteLine("      Paradox Heightmap Stitcher Tool");
Console.WriteLine("==============================================");
Console.ResetColor();

// ---------------------------------------------------------
// 1. INTERACTIVE INPUT SECTION
// ---------------------------------------------------------

// Helper to sanitize paths (remove quotes from "Copy as path")
static string ReadInput(string prompt)
{
   Console.Write(prompt);
   var input = Console.ReadLine()?.Trim();
   return input?.Replace("\"", "") ?? string.Empty;
}

// 1. Input Folder
string inputFolder;
string binPath;
string infoPath;

while (true)
{
   inputFolder = ReadInput("\n[1/4] Enter Input Folder (containing heightmap.bin): ");

   if (string.IsNullOrWhiteSpace(inputFolder))
      continue;

   binPath = Path.Combine(inputFolder, "heightmap.bin");
   infoPath = Path.Combine(inputFolder, "heightmap.info");

   if (Directory.Exists(inputFolder) && File.Exists(binPath) && File.Exists(infoPath))
   {
      Console.ForegroundColor = ConsoleColor.Green;
      Console.WriteLine($"   -> Found heightmap files.");
      Console.ResetColor();
      break;
   }

   Console.ForegroundColor = ConsoleColor.Red;
   Console.WriteLine($"   -> Error: Could not find 'heightmap.bin' or 'heightmap.info' in that folder.");
   Console.ResetColor();
}

// 2. Output Folder
string outputDir;
while (true)
{
   outputDir = ReadInput("\n[2/4] Enter Output Folder: ");
   if (!string.IsNullOrWhiteSpace(outputDir))
      break;
}

// 3. Start LOD
int configStartLod;
while (true)
{
   var input = ReadInput("\n[3/4] Enter Start LOD (0 = Highest/Largest): ");
   if (int.TryParse(input, out configStartLod) && configStartLod >= 0)
      break;

   Console.WriteLine("   -> Please enter a valid positive integer.");
}

// 4. End LOD
int configEndLod;
while (true)
{
   var input = ReadInput("\n[4/4] Enter End LOD (-1 = Extract All): ");
   if (int.TryParse(input, out configEndLod) && configEndLod >= -1)
      break;

   Console.WriteLine("   -> Please enter a valid integer (-1 or >= 0).");
}

Console.WriteLine("\n----------------------------------------------");
Console.WriteLine("Starting Processing...");
Console.WriteLine("----------------------------------------------");

// ---------------------------------------------------------
// 2. SETUP & CONFIG
// ---------------------------------------------------------

Configuration.Default.PreferContiguousImageBuffers = true;
// 3. Parse Metadata
Console.Write("Parsing info file... ");
var metadata = MetadataParser.Parse(await File.ReadAllTextAsync(infoPath));
Console.WriteLine($"Done.");
Console.WriteLine($"Source Resolution: {metadata.Width} x {metadata.Height}");
Console.WriteLine($"Total Tiles:       {metadata.Tiles.Count}");

if (!Directory.Exists(outputDir))
   Directory.CreateDirectory(outputDir);

using var binHandle = File.OpenHandle(binPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);

var currentW = metadata.Width;
var currentH = metadata.Height;
var tileCursor = 0;
var lodLevel = 0;

var totalStopwatch = Stopwatch.StartNew();

// ---------------------------------------------------------
// 4. MAIN PROCESSING LOOP
// ---------------------------------------------------------

while (currentW > 0 && currentH > 0 && tileCursor < metadata.Tiles.Count)
{
   var cols = (currentW + metadata.TileSize - 1) / metadata.TileSize;
   var rows = (currentH + metadata.TileSize - 1) / metadata.TileSize;
   var tilesInLod = cols * rows;

   // --- RANGE CHECK ---

   // Check Max Limit
   if (configEndLod != -1 && lodLevel > configEndLod)
   {
      Console.ForegroundColor = ConsoleColor.Yellow;
      Console.WriteLine($"\nReached Limit (LOD {configEndLod}). Stopping.");
      Console.ResetColor();
      break;
   }

   // Check Min Limit 
   if (lodLevel < configStartLod)
   {
      Console.WriteLine($"Skipping LOD {lodLevel} ({currentW}x{currentH})...");
      tileCursor += tilesInLod;
      currentW /= 2;
      currentH /= 2;
      lodLevel++;
      continue;
   }

   Console.ForegroundColor = ConsoleColor.Cyan;
   Console.WriteLine($"\n--- Processing LOD {lodLevel}: {currentW}x{currentH} ---");
   Console.ResetColor();

   var tempRawFile = Path.Combine(outputDir, $"temp_lod{lodLevel}.raw");

   // STEP A: Stitch tiles to a raw temporary file
   await using (var outputStream = new FileStream(tempRawFile, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 64 * 1024))
   {
      var stripSizeBytes = (long)currentW * metadata.TileSize * 2;
      var stripBuffer = new byte[stripSizeBytes];

      var tilesProcessed = 0;
      await using var progressTimer = new Timer(_ =>
                                                {
                                                   Console
                                                     .Write($"\rStitching: {tilesProcessed}/{tilesInLod} tiles ({(double)tilesProcessed / tilesInLod * 100:F1}%)");
                                                },
                                                null,
                                                1000,
                                                1000);

      // Iterate output rows Top-to-Bottom
      for (var destRow = 0; destRow < rows; destRow++)
      {
         // Calculate corresponding input row Bottom-to-Top (Paradox Y-Flip)
         var sourceRow = (rows - 1) - destRow;

         Array.Clear(stripBuffer);

         var startCol = 0;
         var endCol = cols;

         await Parallel.ForAsync(startCol,
                                 endCol,
                                 new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                                 async (col, ct) =>
                                 {
                                    var tileIndex = tileCursor + (sourceRow * cols) + col;

                                    if (tileIndex >= metadata.Tiles.Count)
                                       return;

                                    var tileInfo = metadata.Tiles[tileIndex];

                                    var pngBuffer = ArrayPool<byte>.Shared.Rent(tileInfo.Size);
                                    try
                                    {
                                       await RandomAccess.ReadAsync(binHandle, pngBuffer.AsMemory(0, tileInfo.Size), tileInfo.Offset, ct);

                                       using var tileImage = Image.Load<L16>(pngBuffer.AsSpan(0, tileInfo.Size));

                                       tileImage.ProcessPixelRows(accessor =>
                                       {
                                          for (var y = 0; y < tileImage.Height; y++)
                                          {
                                             var pixelRow = accessor.GetRowSpan(y);
                                             var byteRow = MemoryMarshal.AsBytes(pixelRow);

                                             var destOffset = ((long)y * currentW + (long)col * metadata.TileSize) * 2;

                                             if (destOffset + byteRow.Length <= stripBuffer.LongLength)
                                             {
                                                byteRow.CopyTo(stripBuffer.AsSpan((int)destOffset, byteRow.Length));
                                             }
                                          }
                                       });
                                    }
                                    finally
                                    {
                                       ArrayPool<byte>.Shared.Return(pngBuffer);
                                    }
                                 });

         await outputStream.WriteAsync(stripBuffer);
         tilesProcessed += (endCol - startCol);
      }
   }

   Console.WriteLine("\nStitching done. Streaming to TIFF...");

   GC.Collect();
   GC.WaitForPendingFinalizers();

   // STEP B: Stream Raw File into ImageSharp and Save as TIFF
   try
   {
      using var finalImage = new Image<L16>(currentW, currentH);

      await using (var fs = new FileStream(tempRawFile, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan))
      {
         var rowBuffer = new byte[currentW * 2];
         Console.WriteLine("Streaming raw data into image memory...");

         finalImage.ProcessPixelRows(accessor =>
         {
            for (var y = 0; y < accessor.Height; y++)
            {
               var bytesToRead = rowBuffer.Length;
               var bytesRead = 0;
               while (bytesRead < bytesToRead)
               {
                  var n = fs.Read(rowBuffer, bytesRead, bytesToRead - bytesRead);
                  if (n == 0)
                     break;

                  bytesRead += n;
               }

               var pixelRow = accessor.GetRowSpan(y);
               var rawDataSpan = MemoryMarshal.Cast<byte, L16>(rowBuffer);
               rawDataSpan.CopyTo(pixelRow);
            }
         });
      }

      var tiffPath = Path.Combine(outputDir, $"heightmap_lod{lodLevel}.tif");
      Console.WriteLine($"Saving {tiffPath}...");

      var encoder = new TiffEncoder { Compression = TiffCompression.None };
      await finalImage.SaveAsTiffAsync(tiffPath, encoder);
      Console.ForegroundColor = ConsoleColor.Green;
      Console.WriteLine($"-> Success: {Path.GetFileName(tiffPath)}");
      Console.ResetColor();
   }
   catch (Exception ex)
   {
      Console.ForegroundColor = ConsoleColor.Red;
      Console.WriteLine($"CRITICAL ERROR on LOD {lodLevel}: {ex.Message}");
      Console.ResetColor();
   }

   try
   {
      File.Delete(tempRawFile);
   }
   catch
   {
      /* Ignored */
   }

   // Prepare for next iteration
   tileCursor += tilesInLod;
   currentW /= 2;
   currentH /= 2;
   lodLevel++;

   GC.Collect();
}

totalStopwatch.Stop();
Console.WriteLine($"\n==============================================");
Console.WriteLine($"All Done! Total time: {totalStopwatch.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"Press Enter to exit...");
Console.ReadLine();

// ---------------------------------------------------------
// DATA TYPES & PARSER
// ---------------------------------------------------------
internal record struct TileDef(long Offset, int Size);
internal record Metadata(int Width, int Height, int TileSize, List<TileDef> Tiles);

internal static partial class MetadataParser
{
   [GeneratedRegex(@"source_resolution=\{\s*(\d+)\s+(\d+)\s*\}")]
   private static partial Regex ResRegex();

   [GeneratedRegex(@"tile_size=(\d+)")]
   private static partial Regex TileSizeRegex();

   [GeneratedRegex(@"offset=(\d+)\s+size=(\d+)")]
   private static partial Regex TileDataRegex();

   public static Metadata Parse(string content)
   {
      var resMatch = ResRegex().Match(content);
      if (!resMatch.Success)
         throw new Exception("Could not find source_resolution");

      var w = int.Parse(resMatch.Groups[1].ValueSpan);
      var h = int.Parse(resMatch.Groups[2].ValueSpan);

      var tsMatch = TileSizeRegex().Match(content);
      var tileSize = tsMatch.Success ? int.Parse(tsMatch.Groups[1].ValueSpan) : 128;

      var tiles = new List<TileDef>(50000);

      foreach (var match in TileDataRegex().EnumerateMatches(content))
      {
         var matchSpan = content.AsSpan(match.Index, match.Length);
         var splitIdx = matchSpan.IndexOf("size=");
         var part1 = matchSpan[..splitIdx];
         var part2 = matchSpan[splitIdx..];

         var offset = long.Parse(part1[7..].Trim());
         var size = int.Parse(part2[5..].Trim());
         tiles.Add(new(offset, size));
      }

      return new(w, h, tileSize, tiles);
   }
}