// Lab-only: give the build its own save folder (%LOCALAPPDATA%\PonyvaniaNetLab) so tests never touch real saves.
var s = Data.Strings.MakeString("PonyvaniaNetLab");
Data.GeneralInfo.Name = s;
Console.WriteLine("lab name set: " + Data.GeneralInfo.Name.Content + " / display " + Data.GeneralInfo.DisplayName.Content + " / file " + Data.GeneralInfo.FileName.Content);
