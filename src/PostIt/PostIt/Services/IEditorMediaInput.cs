using System;

namespace PostIt.Services;

public interface IEditorMediaInput
{
    event Action<string>? Failed;
    void Cancel();
}
