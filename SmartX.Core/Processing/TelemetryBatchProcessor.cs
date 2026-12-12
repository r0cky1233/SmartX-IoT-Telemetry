namespace SmartX.Core
{
    public class TelemetryBatchProcessor
    {
        // Processes a jagged array representing sensor readings grouped by zones (rows) and time intervals (columns)
        public double[] ProcessBatchAverages(double[][] batchData)
        {
            if (batchData == null || batchData.Length == 0)
            {
                return System.Array.Empty<double>();
            }

            var zoneAverages = new double[batchData.Length];

            for (int i = 0; i < batchData.Length; i++)
            {
                if (batchData[i] == null || batchData[i].Length == 0)
                {
                    zoneAverages[i] = 0.0;
                    continue;
                }

                double sum = 0.0;
                for (int j = 0; j < batchData[i].Length; j++)
                {
                    sum += batchData[i][j];
                }

                zoneAverages[i] = sum / batchData[i].Length;
            }

            return zoneAverages;
        }
    }
}