namespace Uicheck.Core.Shots;

// Whether a picture was decoded, or why not.
internal enum PngStatus
{
    // The pixels are there.
    Ok,

    // No regular file is there to open.
    NoFile,

    // The file is no well-formed PNG, or it breaks a guard of the decoder.
    Bad,

    // The file is a well-formed PNG the decoder does not read.
    Unsupported,
}
