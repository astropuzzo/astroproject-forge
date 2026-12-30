# Quick start

AstroProject Forge prepares a PixInsight WeightedBatchPreprocessing project without modifying the original files.

1. **Drop the night's folder** on the window. Lights and Flats together are fine. A folder that holds only master Darks and Bias becomes your master library and is remembered.
2. **Check the project.** At the top are its **name**, where to **save** it and the **results** folder for WBPP. Below, one line per night: open an amber label to see what is missing or to choose. Untick a night to leave it out.
3. **Look at the frames.** Click or drag on the strip, or use the arrow keys. `Delete` leaves a frame out; when some are softer than the rest, one button leaves them all out.
4. **Create project**, then **Open in PixInsight**. WBPP opens filled in and does not start by itself: check **Calibration**, then press **Run**.

Another night of the same target? Drop its folder: the app finds the project and adds only the new files. To keep it apart, choose **Make a new one**, or change the name or the destination.

Click the camera line over the photograph to correct camera, telescope, reducer or pixel size. Click a filter's name to say which filter it really is. **Correct data** changes gain, offset, temperature, filter and night of the selected line. **Settings** holds the language, the hour a new night starts, the values to use when a file does not give them, and the free space to leave on the drive.

The project also contains a `.xpsm` process icon and a `.js` launcher, to open WBPP by hand. Direct launch requires PixInsight 1.9.4 or newer in its standard installation location.

An observing night may cross midnight: frames taken before noon belong to the evening before. The hour can be changed in **Settings**.

To report an error use **Settings → Report a problem**; **Open the log** shows the folder with the app's log.
