
sudo apt install -y dotnet-sdk-10.0

cd ConnectFour/server
make clean
make

./server 0.0.0.0 10000 10 20 4

cd ConnectFour

dotnet build
dotnet run
