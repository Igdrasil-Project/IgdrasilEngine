namespace IgdrasilManagedBootstrap;

internal interface IActivationStore
{
    string Device(string scope);
    byte[]? Read(string scope);
    void Write(string scope, byte[] data);
    void Remove(string scope);
}
