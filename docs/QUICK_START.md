# Quick start

AstroProject Forge prepares a PixInsight WeightedBatchPreprocessing project without modifying the original files.

1. **Drop the night's folder** on the window. Lights and Flats together are fine, and so are several targets. A folder that holds only master Darks and Bias becomes your master library and is remembered.
2. **Look at the nights.** Each ring is one night. Point at it to read when it was shot and what calibrates it; click it to see its files and leave some out. Amber marks what needs an answer: click it to see what is missing or to choose.
3. **Check the name**, where to **save** the project and the **results** folder for WBPP, at the bottom.
4. **Create project**, then **Open in PixInsight**. WBPP opens filled in and does not start by itself: check **Calibration**, then press **Run**.

Another night of the same target? Drop its folder: the app finds the project and adds only the new files. To keep it apart, choose **Make a new one**, or change the name or the destination.

Several targets in the folder? A button for each appears at the top, or **N more targets** when they are many: the list shows the hours of each in every filter. They are separate projects; **All together** makes a single one.

Click the field at the top left to correct camera, telescope, reducer or pixel size. Click a filter's name to say which filter it really is. In an open night every line can be changed: filter, gain, offset, temperature and night. **List** shows the same project as folders, sessions and files; **Folders** says where the files come from, and adds or removes them. **Settings** holds the language, the animations, the hour a new night starts, the values to use when a file does not give them, the free space to leave on the drive, and the updates, which download by themselves and are installed when you ask.

The project also contains a `.xpsm` process icon and a `.js` launcher, to open WBPP by hand. Direct launch requires PixInsight 1.9.4 or newer in its standard installation location.

An observing night may cross midnight: frames taken before noon belong to the evening before. The hour can be changed in **Settings**.

When something is missing, click the place in amber, or **Show me** at the bottom: the app says what is needed, lists the nearest files and how they differ, and lets you choose, correct a wrong value, use Flats that carry another filter's name or none, or leave the frame out. **Master library** shows the Darks you have by exposure and temperature, and the ones to shoot.

To report an error use **Settings → Report a problem**; **Open the log** shows the folder with the app's log.
